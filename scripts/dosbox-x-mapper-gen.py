#!/usr/bin/env python3
"""Writes DOSBox-X's default mapper bindings (SDL2 builds) as the C string winevdm puts in the mapper file it gives
DOSBox-X, ahead of its controller bindings. A DOSBox-X mapper file replaces every default binding, so it has to list
them all: the keyboard keys, the modifier and host keys, the hotkeys and the emulated joystick.

Usage: python3 -I scripts/dosbox-x-mapper-gen.py DOSBOX_X_SOURCE SDL_SCANCODE_H > mapper.inc
  DOSBOX_X_SOURCE: a checkout of https://github.com/joncampbell123/dosbox-x at the release tag to match
  SDL_SCANCODE_H:  include/SDL_scancode.h of SDL 2
Paste the output between the "DOSBox-X default mapper" markers in programs/winevdm/winevdm.c."""
import os
import re
import sys


def scancodes(header):
    codes = {}
    for name, value in re.findall(r"\b(SDL_SCANCODE_\w+)\s*=\s*(\d+)", open(header).read()):
        codes[name] = int(value)
    return codes


def preprocess(lines):
    """keeps the lines a Linux SDL2 build compiles (the conditionals around DOSBox-X's key tables)"""
    defined = {"C_SDL2": True, "MACOSX": False, "WIN32": False, "__linux__": True, "SDL_DOSBOX_X_SPECIAL": False,
               "C_HX_DOS": False}

    def evaluate(cond):
        """a conditional it cannot read (version checks and the like) counts as false"""
        cond = re.sub(r"/\*.*?\*/", "", cond)
        cond = re.sub(r"\b\w+\s*\([^()]*\)", lambda m: m.group(0) if m.group(0).startswith("defined") else "False",
                      cond)
        cond = re.sub(r"defined\s*\(\s*(\w+)\s*\)", lambda m: str(defined.get(m.group(1), False)), cond)
        cond = re.sub(r"\b([A-Za-z_]\w*)\b", lambda m: m.group(1) if m.group(1) in ("True", "False")
                      else str(defined.get(m.group(1), False)), cond)
        cond = cond.replace("||", " or ").replace("&&", " and ").replace("!", " not ")
        try:
            return bool(eval(cond, {"__builtins__": {}}))
        except Exception:
            return False

    out, stack = [], []   # stack of (taking, taken_already)
    for line in lines:
        s = line.strip()
        if s.startswith("#ifdef"):
            v = defined.get(s.split()[1], False)
            stack.append([v, v])
        elif s.startswith("#ifndef"):
            v = not defined.get(s.split()[1], False)
            stack.append([v, v])
        elif s.startswith("#if"):
            v = evaluate(s[3:].split("//")[0])
            stack.append([v, v])
        elif s.startswith("#elif"):
            v = not stack[-1][1] and evaluate(s[5:].split("//")[0])
            stack[-1] = [v, stack[-1][1] or v]
        elif s.startswith("#else"):
            stack[-1] = [not stack[-1][1], True]
        elif s.startswith("#endif"):
            if stack:
                stack.pop()
        elif all(t for t, _ in stack):
            out.append(line)
    return out


def main():
    src, header = sys.argv[1], sys.argv[2]
    codes = scancodes(header)
    mapper = open(os.path.join(src, "src/gui/sdl_mapper.cpp")).read().splitlines()
    text = "\n".join(preprocess(mapper))

    # the SDL2 DefaultKeys table
    table = text[text.index("} DefaultKeys[]={"):]
    table = table[:table.index("{nullptr, 0}")]
    table = re.sub(r"/\*.*?\*/|//[^\n]*", "", table, flags=re.S)
    binds = ['key_%s "key %d"' % (n, codes[c]) for n, c in re.findall(r'\{"(\w+)",\s*(SDL_SCANCODE_\w+)\s*\}', table)]

    # modifier and host keys, as CreateDefaultBinds makes them
    for event, key in (("mod_1", "RCTRL"), ("mod_1", "LCTRL"), ("mod_2", "RALT"), ("mod_2", "LALT"),
                       ("mod_3", "RSHIFT"), ("mod_3", "LSHIFT"), ("host", "F12")):
        binds.append('%s "key %d"' % (event, codes["SDL_SCANCODE_" + key]))

    # the hotkeys: the MK_ keys of CHandlerEvent::MakeDefaultBind and every MAPPER_AddHandler call
    make_default = text[text.index("void MakeDefaultBind(char * buf)"):]
    make_default = make_default[:make_default.index("sprintf(buf")]
    mk = {}
    for cases, key in re.findall(r"((?:case\s+MK_\w+\s*:\s*)+)\s*key\s*=\s*(SDL_SCANCODE_\w+)\s*;", make_default):
        for name in re.findall(r"MK_\w+", cases):
            mk[name] = codes[key]
    for i in range(12):
        mk["MK_f%d" % (i + 1)] = codes["SDL_SCANCODE_F1"] + i
    mods = {"MMOD1": 1, "MMOD2": 2, "MMOD3": 4, "MMODHOST": 8, "0": 0}
    seen = set()
    for root, _, files in sorted(os.walk(os.path.join(src, "src"))):
        for f in sorted(files):
            if not f.endswith(".cpp"):
                continue
            # every registration, whatever it is compiled for: a binding to an event a build lacks is ignored
            code = open(os.path.join(root, f), errors="replace").read()
            code = re.sub(r"/\*.*?\*/|//[^\n]*", "", code, flags=re.S)
            for key, mod, name in re.findall(r'MAPPER_AddHandler\(\s*[^,]+,\s*(MK_\w+)\s*,\s*([\w|\s]+?)\s*,\s*"(\w+)"',
                                             code):
                if key == "MK_nothing" or name in seen or key not in mk:
                    continue
                seen.add(name)
                m = 0
                for part in mod.split("|"):
                    m |= mods[part.strip()]
                binds.append('hand_%s "key %d%s%s%s%s"' % (name, mk[key], " mod1" if m & 1 else "",
                                                           " mod2" if m & 2 else "", " mod3" if m & 4 else "",
                                                           " host" if m & 8 else ""))

    # the emulated joysticks, from CreateDefaultBinds
    default = text[text.index("static void CreateDefaultBinds(void)"):]
    default = default[:default.index("\n}")]
    binds += [b.strip() for b in re.findall(r'sprintf\(buffer,"((?:jbutton|jaxis|jhat)[^"\\]*(?:\\"[^"\\]*)*)"\)', default)]
    binds = [b.replace('\\"', '"') for b in binds]

    print("    /* DOSBox-X default mapper: generated by scripts/dosbox-x-mapper-gen.py */")
    for b in binds:
        print('    "%s\\n"' % b.replace('"', '\\"'))
    print("    /* end of DOSBox-X default mapper */")


if __name__ == "__main__":
    main()
