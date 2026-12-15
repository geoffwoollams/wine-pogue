// The phone's built-in effects as one HLSL shader compiled (with D3DCompile) for each set of features a game uses.
using System;
using System.Collections.Generic;
using System.Text;
using WinePogue.Phone;
using WinePogue.Phone.Native;
using static WinePogue.Phone.Native.D3D11;
using static WinePogue.Phone.Native.D3DConst;

namespace Microsoft.Xna.Framework.Graphics
{
    [Flags]
    internal enum ShaderFeatures
    {
        None = 0, Texture = 1, VertexColor = 2, Lighting = 4, Fog = 8, AlphaTest = 0x10, DualTexture = 0x20,
        Skin1 = 0x40, Skin2 = 0x80, Skin4 = 0x100, EnvironmentMap = 0x200, Sprite = 0x400, Blit = 0x800,
    }

    internal sealed unsafe class ShaderProgram
    {
        public IntPtr Vs, Ps;
        public byte[] VsCode;
        public readonly List<(string, int)> Inputs = new List<(string, int)>();
        static readonly Dictionary<ShaderFeatures, ShaderProgram> cache = new Dictionary<ShaderFeatures, ShaderProgram>();

        /* the constant buffer every program reads (float4 registers) */
        public const int Registers = 30 + 72 * 3, Bytes = Registers * 16;
        public const int RegWorldViewProj = 0, RegWorld = 4, RegWorldInvTrans = 8, RegDiffuse = 12, RegEmissive = 13, RegSpecular = 14,
            RegEye = 15, RegFogVector = 16, RegFogColor = 17, RegAlphaTest = 18, RegLightDir = 19, RegLightDiffuse = 22, RegLightSpecular = 25,
            RegEnv = 28, RegEnvSpecular = 29, RegBones = 30;

        const string Source = @"
cbuffer Params : register(b0)
{
    row_major float4x4 WorldViewProj;
    row_major float4x4 World;
    row_major float4x4 WorldInvTrans;
    float4 DiffuseColor;
    float4 EmissiveSpec;      // rgb emissive, a specular power
    float4 SpecularColor;
    float4 EyePosition;
    float4 FogVector;
    float4 FogColor;
    float4 AlphaTest;         // x reference, y function
    float4 LightDirection[3];
    float4 LightDiffuse[3];
    float4 LightSpecular[3];
    float4 EnvParams;         // x amount, y fresnel
    float4 EnvSpecular;
    float4 Bones[216];
};
Texture2D Tex0 : register(t0);
Texture2D Tex1 : register(t1);
TextureCube EnvTex : register(t1);
SamplerState Samp0 : register(s0);
SamplerState Samp1 : register(s1);

struct VSIn
{
#if BLIT
    uint id : SV_VertexID;
#else
    float4 pos : POSITION;
#endif
#if VCOLOR
    float4 color : COLOR0;
#endif
#if TEX || DUAL
    float2 uv : TEXCOORD0;
#endif
#if DUAL
    float2 uv2 : TEXCOORD1;
#endif
#if LIGHT
    float3 normal : NORMAL0;
#endif
#if SKIN
    uint4 indices : BLENDINDICES0;
    float4 weights : BLENDWEIGHT0;
#endif
};
struct VSOut
{
    float4 pos : SV_Position;
    float4 diffuse : COLOR0;
    float4 specular : COLOR1;   // rgb specular, a fog
    float2 uv : TEXCOORD0;
    float2 uv2 : TEXCOORD1;
    float3 env : TEXCOORD2;
};

VSOut VS(VSIn i)
{
    VSOut o = (VSOut)0;
#if BLIT
    float2 c = float2((i.id << 1) & 2, i.id & 2);
    o.pos = float4(c * float2(2, -2) + float2(-1, 1), 0, 1);
    o.uv = c;
    o.diffuse = 1;
    return o;
#else
    float4 pos = i.pos;
#if LIGHT
    float3 normal = i.normal;
#endif
#if SKIN
    float4 c0 = 0, c1 = 0, c2 = 0;
    [unroll] for (int b = 0; b < SKIN; b++)
    {
        uint n = i.indices[b] * 3;
        float w = i.weights[b];
        c0 += Bones[n] * w; c1 += Bones[n + 1] * w; c2 += Bones[n + 2] * w;
    }
    pos = float4(dot(pos, c0), dot(pos, c1), dot(pos, c2), 1);
#if LIGHT
    normal = float3(dot(normal, c0.xyz), dot(normal, c1.xyz), dot(normal, c2.xyz));
#endif
#endif
    o.pos = mul(pos, WorldViewProj);
    float4 diffuse = DiffuseColor;
    float3 specular = 0;
#if LIGHT
    float3 worldPos = mul(pos, World).xyz;
    float3 n = normalize(mul(normal, (float3x3)WorldInvTrans));
    float3 eye = normalize(EyePosition.xyz - worldPos);
    float3 dsum = 0, ssum = 0;
    [unroll] for (int l = 0; l < 3; l++)
    {
        float3 L = -LightDirection[l].xyz;
        float dotL = dot(L, n);
        float dotH = dot(normalize(eye + L), n);
        float zeroL = step(0, dotL);
        dsum += LightDiffuse[l].rgb * (zeroL * dotL);
        ssum += LightSpecular[l].rgb * pow(max(dotH, 0.0001) * zeroL, EmissiveSpec.a);
    }
    diffuse = float4(dsum * DiffuseColor.rgb + EmissiveSpec.rgb, DiffuseColor.a);
    specular = ssum * SpecularColor.rgb;
#if ENVMAP
    float3 incident = -eye;
    o.env = reflect(incident, n);
    float fresnel = 1 - saturate(dot(eye, n));
    o.uv2 = float2(EnvParams.x * lerp(1, pow(fresnel, EnvParams.y), step(0.0001, EnvParams.y)), 0);
#endif
#endif
#if VCOLOR
    diffuse *= i.color;
#endif
    o.diffuse = diffuse;
#if FOG
    o.specular = float4(specular, saturate(dot(pos, FogVector)));
#else
    o.specular = float4(specular, 0);
#endif
#if TEX || DUAL
    o.uv = i.uv;
#endif
#if DUAL
    o.uv2 = i.uv2;
#endif
    return o;
#endif
}

float4 PS(VSOut i) : SV_Target
{
    float4 color = i.diffuse;
#if TEX || BLIT
    color *= Tex0.Sample(Samp0, i.uv);
#endif
#if DUAL
    float4 overlay = Tex1.Sample(Samp1, i.uv2);
    color.rgb *= 2 * overlay.rgb;
#endif
#if ATEST
    float a = color.a, r = AlphaTest.x;
    int f = (int)AlphaTest.y;
    bool keep = f == 0 ? true : f == 1 ? false : f == 2 ? a < r : f == 3 ? a <= r : f == 4 ? abs(a - r) < 0.5 / 255 :
                f == 5 ? a >= r : f == 6 ? a > r : abs(a - r) >= 0.5 / 255;
    clip(keep ? 1 : -1);
#endif
#if ENVMAP
    float4 env = EnvTex.Sample(Samp1, i.env);
    color.rgb = lerp(color.rgb, env.rgb * color.a, i.uv2.x);
    color.rgb += EnvSpecular.rgb * env.a * color.a;
#endif
    color.rgb += i.specular.rgb * color.a;
#if FOG
    color.rgb = lerp(color.rgb, FogColor.rgb * color.a, i.specular.a);
#endif
    return color;
}
";

        public static ShaderProgram Get(GraphicsDevice device, ShaderFeatures f)
        {
            lock (cache)
            {
                if (cache.TryGetValue(f, out var p)) return p;
                p = new ShaderProgram(device, f);
                cache[f] = p;
                return p;
            }
        }
        public static ShaderProgram Fallback(GraphicsDevice device) => Get(device, ShaderFeatures.VertexColor);

        ShaderProgram(GraphicsDevice device, ShaderFeatures f)
        {
            var defines = new List<(string, string)>();
            void D(ShaderFeatures flag, string name) { if ((f & flag) != 0) defines.Add((name, "1")); }
            D(ShaderFeatures.Texture, "TEX"); D(ShaderFeatures.VertexColor, "VCOLOR"); D(ShaderFeatures.Lighting, "LIGHT");
            D(ShaderFeatures.Fog, "FOG"); D(ShaderFeatures.AlphaTest, "ATEST"); D(ShaderFeatures.DualTexture, "DUAL");
            D(ShaderFeatures.EnvironmentMap, "ENVMAP"); D(ShaderFeatures.Blit, "BLIT");
            int skin = (f & ShaderFeatures.Skin4) != 0 ? 4 : (f & ShaderFeatures.Skin2) != 0 ? 2 : (f & ShaderFeatures.Skin1) != 0 ? 1 : 0;
            if (skin > 0) defines.Add(("SKIN", skin.ToString()));
            if ((f & ShaderFeatures.Blit) == 0) Inputs.Add(("POSITION", 0));
            if ((f & ShaderFeatures.VertexColor) != 0) Inputs.Add(("COLOR", 0));
            if ((f & (ShaderFeatures.Texture | ShaderFeatures.DualTexture)) != 0) Inputs.Add(("TEXCOORD", 0));
            if ((f & ShaderFeatures.DualTexture) != 0) Inputs.Add(("TEXCOORD", 1));
            if ((f & ShaderFeatures.Lighting) != 0) Inputs.Add(("NORMAL", 0));
            if (skin > 0) { Inputs.Add(("BLENDINDICES", 0)); Inputs.Add(("BLENDWEIGHT", 0)); }

            VsCode = Compile(defines, "VS", "vs_4_0", f);
            var ps = Compile(defines, "PS", "ps_4_0", f);
            IntPtr vs, pps;
            fixed (byte* c = VsCode) Com.Check(CreateVertexShader(device.Device, c, (IntPtr)VsCode.Length, &vs), "CreateVertexShader");
            fixed (byte* c = ps) Com.Check(CreatePixelShader(device.Device, c, (IntPtr)ps.Length, &pps), "CreatePixelShader");
            Vs = vs; Ps = pps;
        }

        static byte[] Compile(List<(string, string)> defines, string entry, string target, ShaderFeatures f)
        {
            var src = Encoding.ASCII.GetBytes(Source);
            // D3D_SHADER_MACRO array, ended by a null pair
            var strings = new List<IntPtr>();
            IntPtr A(string s) { var p = System.Runtime.InteropServices.Marshal.StringToHGlobalAnsi(s); strings.Add(p); return p; }
            var macros = new IntPtr[defines.Count * 2 + 2];
            for (int i = 0; i < defines.Count; i++) { macros[i * 2] = A(defines[i].Item1); macros[i * 2 + 1] = A(defines[i].Item2); }
            try
            {
                fixed (byte* s = src)
                fixed (IntPtr* m = macros)
                {
                    var e = Encoding.ASCII.GetBytes(entry + "\0");
                    var t = Encoding.ASCII.GetBytes(target + "\0");
                    fixed (byte* pe = e)
                    fixed (byte* pt = t)
                    {
                        IntPtr code, errors;
                        int hr = D3DCompile(s, (IntPtr)src.Length, IntPtr.Zero, (IntPtr)m, IntPtr.Zero, pe, pt, 1 << 11 /* optimization level 3 */, 0, &code, &errors);
                        if (errors != IntPtr.Zero)
                        {
                            string msg = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(BlobPointer(errors), (int)BlobSize(errors));
                            Com.Release(errors);
                            if (hr < 0 || msg.Contains("error")) Log.Write($"shader {f} {entry}: {msg}");
                        }
                        Com.Check(hr, $"D3DCompile {f} {entry}");
                        var bytes = new byte[(int)BlobSize(code)];
                        System.Runtime.InteropServices.Marshal.Copy(BlobPointer(code), bytes, 0, bytes.Length);
                        Com.Release(code);
                        return bytes;
                    }
                }
            }
            finally { foreach (var p in strings) System.Runtime.InteropServices.Marshal.FreeHGlobal(p); }
        }
    }

    /* the constants of one effect: written into a dynamic constant buffer when they changed */
    internal sealed unsafe class Constants : IDisposable
    {
        public readonly float[] Data = new float[ShaderProgram.Registers * 4];
        public IntPtr Buffer;
        bool dirty = true;
        readonly GraphicsDevice device;
        public Constants(GraphicsDevice device)
        {
            this.device = device;
            var desc = new D3D11_BUFFER_DESC { ByteWidth = ShaderProgram.Bytes, Usage = USAGE_DYNAMIC, BindFlags = BIND_CONSTANT_BUFFER, CPUAccessFlags = CPU_ACCESS_WRITE };
            IntPtr b;
            Com.Check(CreateBuffer(device.Device, &desc, null, &b), "CreateBuffer (constants)");
            Buffer = b;
        }
        public void Set(int reg, Matrix m)
        {
            int i = reg * 4;
            Data[i] = m.M11; Data[i + 1] = m.M12; Data[i + 2] = m.M13; Data[i + 3] = m.M14;
            Data[i + 4] = m.M21; Data[i + 5] = m.M22; Data[i + 6] = m.M23; Data[i + 7] = m.M24;
            Data[i + 8] = m.M31; Data[i + 9] = m.M32; Data[i + 10] = m.M33; Data[i + 11] = m.M34;
            Data[i + 12] = m.M41; Data[i + 13] = m.M42; Data[i + 14] = m.M43; Data[i + 15] = m.M44;
            dirty = true;
        }
        public void Set(int reg, float x, float y, float z, float w)
        {
            int i = reg * 4;
            Data[i] = x; Data[i + 1] = y; Data[i + 2] = z; Data[i + 3] = w;
            dirty = true;
        }
        public void Set(int reg, Vector3 v, float w) => Set(reg, v.X, v.Y, v.Z, w);
        public void Set(int reg, Vector4 v) => Set(reg, v.X, v.Y, v.Z, v.W);
        /* a bone: its matrix's columns (4x3) */
        public void SetBone(int bone, Matrix m)
        {
            int r = ShaderProgram.RegBones + bone * 3;
            Set(r, m.M11, m.M21, m.M31, m.M41);
            Set(r + 1, m.M12, m.M22, m.M32, m.M42);
            Set(r + 2, m.M13, m.M23, m.M33, m.M43);
        }
        public IntPtr Upload()
        { lock (GraphicsDevice.Sync) {
            if (dirty)
            {
                D3D11_MAPPED_SUBRESOURCE m;
                Com.Check(Map(device.Context, Buffer, 0, MAP_WRITE_DISCARD, 0, &m), "Map (constants)");
                fixed (float* d = Data) System.Buffer.MemoryCopy(d, (void*)m.pData, ShaderProgram.Bytes, ShaderProgram.Bytes);
                Unmap(device.Context, Buffer, 0);
                dirty = false;
            }
            return Buffer;
        } }
        public void Dispose() { Com.SafeRelease(ref Buffer); }
    }

    /* the back buffer drawn onto the window */
    internal static unsafe class Blitter
    {
        static Constants constants;
        public static void Draw(GraphicsDevice device, RenderTarget2D source, D3D11_VIEWPORT vp)
        {
            var program = ShaderProgram.Get(device, ShaderFeatures.Blit);
            constants ??= new Constants(device);
            var ctx = device.Context;
            RSSetViewports(ctx, 1, &vp);
            var r = new D3D11_RECT { left = 0, top = 0, right = 16384, bottom = 16384 };
            RSSetScissorRects(ctx, 1, &r);
            float* f = stackalloc float[4] { 1, 1, 1, 1 };
            OMSetBlendState(ctx, BlendState.Opaque.Get(device), f, 0xffffffff);
            OMSetDepthStencilState(ctx, DepthStencilState.None.Get(device), 0);
            RSSetState(ctx, RasterizerState.CullNone.Get(device));
            VSSetShader(ctx, program.Vs);
            PSSetShader(ctx, program.Ps);
            IntPtr cb = constants.Upload();
            VSSetConstantBuffers(ctx, 0, 1, &cb);
            PSSetConstantBuffers(ctx, 0, 1, &cb);
            IntPtr srv = source.Srv;
            PSSetShaderResources(ctx, 0, 1, &srv);
            IntPtr samp = SamplerState.LinearClamp.Get(device);
            PSSetSamplers(ctx, 0, 1, &samp);
            IASetInputLayout(ctx, IntPtr.Zero);
            IASetPrimitiveTopology(ctx, TOPOLOGY_TRIANGLELIST);
            D3D11.Draw(ctx, 3, 0);
            IntPtr none = IntPtr.Zero;
            PSSetShaderResources(ctx, 0, 1, &none);
        }
    }
}
