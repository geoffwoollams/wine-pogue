// The test bench's CPU: arm_run() (armcpu.h) on the ARM JIT that wowarmhw.dll uses (dynarmic with
// patches/dynarmic), for armrun.c (difftest.py) and armpe.c. One CPU, one thread; guest addresses are host
// addresses in the low 4 GB, as under WoW64.
// JIT_UNSAFE=1 adds wowarmhw's unsafe optimizations (it ignores FPSCR's rounding mode for VFP: last-bit differences
// in difftest cases that set one); JIT_CYCLES=1 counts instructions into cpu->steps (armpe's speed figures).
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <memory>
#include <optional>
#include <dynarmic/interface/A32/a32.h>
#include <dynarmic/interface/A32/config.h>
#include <dynarmic/interface/A32/coprocessor.h>
#include <dynarmic/interface/exclusive_monitor.h>

extern "C" {
#include "armcpu.h"
}

using namespace Dynarmic;

static void *host(uint32_t addr) { return reinterpret_cast<void *>(static_cast<uintptr_t>(addr)); }

struct Bench final : A32::UserCallbacks {
    arm_cpu *cpu = nullptr;
    A32::Jit *jit = nullptr;

    template<class T> T load(uint32_t a) { T v; memcpy(&v, host(a), sizeof v); return v; }
    template<class T> void store(uint32_t a, T v) { memcpy(host(a), &v, sizeof v); }
    template<class T> bool exchange(uint32_t a, T v, T expected) {
        return __atomic_compare_exchange_n(static_cast<T *>(host(a)), &expected, v, false, __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST);
    }

    std::optional<uint32_t> MemoryReadCode(uint32_t a) override { return load<uint32_t>(a); }
    uint8_t MemoryRead8(uint32_t a) override { return load<uint8_t>(a); }
    uint16_t MemoryRead16(uint32_t a) override { return load<uint16_t>(a); }
    uint32_t MemoryRead32(uint32_t a) override { return load<uint32_t>(a); }
    uint64_t MemoryRead64(uint32_t a) override { return load<uint64_t>(a); }
    void MemoryWrite8(uint32_t a, uint8_t v) override { store(a, v); }
    void MemoryWrite16(uint32_t a, uint16_t v) override { store(a, v); }
    void MemoryWrite32(uint32_t a, uint32_t v) override { store(a, v); }
    void MemoryWrite64(uint32_t a, uint64_t v) override { store(a, v); }
    bool MemoryWriteExclusive8(uint32_t a, uint8_t v, uint8_t e) override { return exchange(a, v, e); }
    bool MemoryWriteExclusive16(uint32_t a, uint16_t v, uint16_t e) override { return exchange(a, v, e); }
    bool MemoryWriteExclusive32(uint32_t a, uint32_t v, uint32_t e) override { return exchange(a, v, e); }
    bool MemoryWriteExclusive64(uint32_t a, uint64_t v, uint64_t e) override { return exchange(a, v, e); }

    // the Thumb instruction at pc, both halfwords for a 32-bit one
    uint32_t instruction(uint32_t pc) {
        uint16_t first = load<uint16_t>(pc);
        return first >= 0xe800 ? (uint32_t)first << 16 | load<uint16_t>(pc + 2) : first;
    }
    void halt(arm_stop why, uint32_t pc, uint32_t info) {
        cpu->stop = why;
        cpu->stop_info = info;
        jit->Regs()[15] = pc;
        jit->HaltExecution();
    }
    void InterpreterFallback(uint32_t pc, size_t) override { halt(ARM_STOP_UDF, pc, instruction(pc)); }
    void CallSVC(uint32_t imm) override {
        cpu->stop = ARM_STOP_SVC;
        cpu->stop_info = imm;
        jit->HaltExecution();
    }
    void ExceptionRaised(uint32_t pc, A32::Exception e) override {
        if (e == A32::Exception::Breakpoint) halt(ARM_STOP_BKPT, pc, 0);
        else halt(ARM_STOP_UDF, pc, instruction(pc));
    }
    void AddTicks(uint64_t ticks) override { cpu->steps += ticks; }
    uint64_t GetTicksRemaining() override { return 1ull << 40; }
};

// CP15 c13 TPIDRURW (opc2 2) and TPIDRURO (opc2 3): Windows keeps the TEB in TPIDRURW
struct ThreadIdRegisters final : A32::Coprocessor {
    arm_cpu **cpu;
    explicit ThreadIdRegisters(arm_cpu **c) : cpu(c) {}
    CallbackOrAccessOneWord word(bool two, unsigned opc1, A32::CoprocReg n, A32::CoprocReg m, unsigned opc2) {
        if (two || opc1 || n != A32::CoprocReg::C13 || m != A32::CoprocReg::C0) return std::monostate{};
        if (opc2 == 2) return &(*cpu)->tpidrurw;
        if (opc2 == 3) return &(*cpu)->tpidruro;
        return std::monostate{};
    }
    std::optional<Callback> CompileInternalOperation(bool, unsigned, A32::CoprocReg, A32::CoprocReg, A32::CoprocReg, unsigned) override { return std::nullopt; }
    CallbackOrAccessOneWord CompileSendOneWord(bool t, unsigned o1, A32::CoprocReg n, A32::CoprocReg m, unsigned o2) override { return word(t, o1, n, m, o2); }
    CallbackOrAccessOneWord CompileGetOneWord(bool t, unsigned o1, A32::CoprocReg n, A32::CoprocReg m, unsigned o2) override { return word(t, o1, n, m, o2); }
    CallbackOrAccessTwoWords CompileSendTwoWords(bool, unsigned, A32::CoprocReg) override { return std::monostate{}; }
    CallbackOrAccessTwoWords CompileGetTwoWords(bool, unsigned, A32::CoprocReg) override { return std::monostate{}; }
    std::optional<Callback> CompileLoadWords(bool, bool, A32::CoprocReg, std::optional<uint8_t>) override { return std::nullopt; }
    std::optional<Callback> CompileStoreWords(bool, bool, A32::CoprocReg, std::optional<uint8_t>) override { return std::nullopt; }
};

static Bench bench;
static std::unique_ptr<A32::Jit> jit;
static arm_cpu *current;

static void create_jit() {
    static ExclusiveMonitor monitor(1);
    A32::UserConfig config;
    config.callbacks = &bench;
    config.arch_version = A32::ArchVersion::v7;
    config.global_monitor = &monitor;
    config.fastmem_pointer = 0;
    config.fastmem_exclusive_access = true;
    config.coprocessors[15] = std::make_shared<ThreadIdRegisters>(&current);
    config.enable_cycle_counting = getenv("JIT_CYCLES") != nullptr;
    if (getenv("JIT_UNSAFE")) {
        config.unsafe_optimizations = true;
        config.optimizations = all_safe_optimizations | OptimizationFlag::Unsafe_IgnoreStandardFPCRValue | OptimizationFlag::Unsafe_IgnoreGlobalMonitor;
    }
    jit = std::make_unique<A32::Jit>(config);
    bench.jit = jit.get();
}

extern "C" enum arm_stop arm_run(struct arm_cpu *c, uint64_t) {
    current = c;
    bench.cpu = c;
    if (!jit) create_jit();
    auto &regs = jit->Regs();
    for (int i = 0; i < 16; i++) regs[i] = c->r[i];
    memcpy(jit->ExtRegs().data(), c->vfp.s, sizeof c->vfp.s);
    jit->SetCpsr(arm_get_apsr(c) | ((c->it & 3) << 25) | (((c->it >> 2) & 0x3f) << 10) | (c->thumb ? 0x20 : 0) | 0x10);
    jit->SetFpscr(c->fpscr);
    c->stop = ARM_RUNNING;
    jit->Run();
    jit->ClearHalt(~HaltReason::CacheInvalidation);
    for (int i = 0; i < 16; i++) c->r[i] = regs[i];
    memcpy(c->vfp.s, jit->ExtRegs().data(), sizeof c->vfp.s);
    const uint32_t cpsr = jit->Cpsr();
    arm_set_apsr(c, cpsr, 0xffffffff);
    c->thumb = (cpsr >> 5) & 1;
    c->it = ((cpsr >> 25) & 3) | (((cpsr >> 10) & 0x3f) << 2);
    c->fpscr = jit->Fpscr();
    return c->stop;
}
