// Direct3D 11, DXGI and the HLSL compiler, called through their COM tables (the slot numbers are those of Wine's
// d3d11.h / dxgi1_2.h). Everything XNA draws goes through here.
using System;
using System.Runtime.InteropServices;

namespace WinePogue.Phone.Native
{
    internal static unsafe class Com
    {
        public static void** Vt(IntPtr p) => *(void***)p;
        public static uint Release(IntPtr p) => p == IntPtr.Zero ? 0 : ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(p)[2])(p);
        public static uint AddRef(IntPtr p) => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(p)[1])(p);
        public static int QueryInterface(IntPtr p, in Guid iid, out IntPtr result)
        {
            IntPtr r;
            fixed (Guid* g = &iid)
            {
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vt(p)[0])(p, g, &r);
                result = r;
                return hr;
            }
        }
        public static void Check(int hr, string what)
        {
            if (hr < 0) throw new InvalidOperationException(what + " failed: 0x" + hr.ToString("x8"));
        }
        public static void SafeRelease(ref IntPtr p) { if (p != IntPtr.Zero) { Release(p); p = IntPtr.Zero; } }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_BUFFER_DESC { public uint ByteWidth, Usage, BindFlags, CPUAccessFlags, MiscFlags, StructureByteStride; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_SUBRESOURCE_DATA { public IntPtr pSysMem; public uint SysMemPitch, SysMemSlicePitch; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_TEXTURE2D_DESC
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_MAPPED_SUBRESOURCE { public IntPtr pData; public uint RowPitch, DepthPitch; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_VIEWPORT { public float TopLeftX, TopLeftY, Width, Height, MinDepth, MaxDepth; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_BOX { public uint left, top, front, right, bottom, back; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_INPUT_ELEMENT_DESC
    {
        public IntPtr SemanticName; public uint SemanticIndex, Format, InputSlot, AlignedByteOffset, InputSlotClass, InstanceDataStepRate;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_RENDER_TARGET_BLEND_DESC
    {
        public int BlendEnable; public uint SrcBlend, DestBlend, BlendOp, SrcBlendAlpha, DestBlendAlpha, BlendOpAlpha; public byte RenderTargetWriteMask;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_BLEND_DESC
    {
        public int AlphaToCoverageEnable, IndependentBlendEnable;
        public D3D11_RENDER_TARGET_BLEND_DESC RT0, RT1, RT2, RT3, RT4, RT5, RT6, RT7;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_DEPTH_STENCILOP_DESC { public uint StencilFailOp, StencilDepthFailOp, StencilPassOp, StencilFunc; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_DEPTH_STENCIL_DESC
    {
        public int DepthEnable; public uint DepthWriteMask, DepthFunc; public int StencilEnable; public byte StencilReadMask, StencilWriteMask;
        public D3D11_DEPTH_STENCILOP_DESC FrontFace, BackFace;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_RASTERIZER_DESC
    {
        public uint FillMode, CullMode; public int FrontCounterClockwise, DepthBias; public float DepthBiasClamp, SlopeScaledDepthBias;
        public int DepthClipEnable, ScissorEnable, MultisampleEnable, AntialiasedLineEnable;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11_SAMPLER_DESC
    {
        public uint Filter, AddressU, AddressV, AddressW; public float MipLODBias; public uint MaxAnisotropy, ComparisonFunc;
        public float B0, B1, B2, B3, MinLOD, MaxLOD;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct DXGI_SWAP_CHAIN_DESC1
    {
        public uint Width, Height, Format; public int Stereo; public uint SampleCount, SampleQuality, BufferUsage, BufferCount, Scaling, SwapEffect, AlphaMode, Flags;
    }

    internal static class D3DConst
    {
        public const uint USAGE_DEFAULT = 0, USAGE_IMMUTABLE = 1, USAGE_DYNAMIC = 2, USAGE_STAGING = 3;
        public const uint BIND_VERTEX_BUFFER = 1, BIND_INDEX_BUFFER = 2, BIND_CONSTANT_BUFFER = 4, BIND_SHADER_RESOURCE = 8, BIND_RENDER_TARGET = 0x20, BIND_DEPTH_STENCIL = 0x40;
        public const uint CPU_ACCESS_WRITE = 0x10000, CPU_ACCESS_READ = 0x20000;
        public const uint MAP_READ = 1, MAP_WRITE = 2, MAP_WRITE_DISCARD = 4, MAP_WRITE_NO_OVERWRITE = 5;
        public const uint CLEAR_DEPTH = 1, CLEAR_STENCIL = 2;
        public const uint RESOURCE_MISC_GENERATE_MIPS = 1;
        // DXGI formats
        public const uint R32G32B32A32_FLOAT = 2, R32G32B32_FLOAT = 6, R16G16B16A16_FLOAT = 10, R16G16B16A16_UNORM = 11, R16G16B16A16_SINT = 14, R16G16B16A16_SNORM = 13,
            R32G32_FLOAT = 16, R10G10B10A2_UNORM = 24, R8G8B8A8_UNORM = 28, R8G8B8A8_UINT = 30, R8G8B8A8_SNORM = 31, R16G16_FLOAT = 34, R16G16_UNORM = 35,
            R16G16_SINT = 38, R16G16_SNORM = 37, R32_FLOAT = 41, D32_FLOAT = 40, D24_UNORM_S8_UINT = 45, R8G8_SNORM = 51, R16_FLOAT = 54, D16_UNORM = 55, R16_UINT = 57, R32_UINT = 42,
            R8_UNORM = 61, A8_UNORM = 65, BC1_UNORM = 71, BC2_UNORM = 74, BC3_UNORM = 77, B5G6R5_UNORM = 85, B5G5R5A1_UNORM = 86, B8G8R8A8_UNORM = 87, B4G4R4A4_UNORM = 115,
            R16G16B16A16_UINT = 12, R32G32B32A32_UINT = 3;
        public const uint TOPOLOGY_POINTLIST = 1, TOPOLOGY_LINELIST = 2, TOPOLOGY_LINESTRIP = 3, TOPOLOGY_TRIANGLELIST = 4, TOPOLOGY_TRIANGLESTRIP = 5;
    }

    internal static unsafe class D3D11
    {
        [DllImport("d3d11.dll")]
        public static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, uint* featureLevels, uint numLevels,
                                                   uint sdkVersion, IntPtr* device, uint* featureLevel, IntPtr* context);
        [DllImport("d3dcompiler_47.dll")]
        public static extern int D3DCompile(byte* src, IntPtr size, IntPtr name, IntPtr defines, IntPtr include, byte* entry, byte* target,
                                            uint flags1, uint flags2, IntPtr* code, IntPtr* errors);

        static void** V(IntPtr p) => Com.Vt(p);
        // ID3D10Blob
        public static IntPtr BlobPointer(IntPtr blob) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)V(blob)[3])(blob);
        public static IntPtr BlobSize(IntPtr blob) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)V(blob)[4])(blob);

        // ID3D11Device
        public static int CreateBuffer(IntPtr d, D3D11_BUFFER_DESC* desc, D3D11_SUBRESOURCE_DATA* data, IntPtr* buf)
            => ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_BUFFER_DESC*, D3D11_SUBRESOURCE_DATA*, IntPtr*, int>)V(d)[3])(d, desc, data, buf);
        public static int CreateTexture2D(IntPtr d, D3D11_TEXTURE2D_DESC* desc, D3D11_SUBRESOURCE_DATA* data, IntPtr* tex)
            => ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, D3D11_SUBRESOURCE_DATA*, IntPtr*, int>)V(d)[5])(d, desc, data, tex);
        public static int CreateShaderResourceView(IntPtr d, IntPtr res, void* desc, IntPtr* view)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void*, IntPtr*, int>)V(d)[7])(d, res, desc, view);
        public static int CreateRenderTargetView(IntPtr d, IntPtr res, void* desc, IntPtr* view)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void*, IntPtr*, int>)V(d)[9])(d, res, desc, view);
        public static int CreateDepthStencilView(IntPtr d, IntPtr res, void* desc, IntPtr* view)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void*, IntPtr*, int>)V(d)[10])(d, res, desc, view);
        public static int CreateInputLayout(IntPtr d, D3D11_INPUT_ELEMENT_DESC* elems, uint count, void* code, IntPtr size, IntPtr* layout)
            => ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_INPUT_ELEMENT_DESC*, uint, void*, IntPtr, IntPtr*, int>)V(d)[11])(d, elems, count, code, size, layout);
        public static int CreateVertexShader(IntPtr d, void* code, IntPtr size, IntPtr* shader)
            => ((delegate* unmanaged[Stdcall]<IntPtr, void*, IntPtr, IntPtr, IntPtr*, int>)V(d)[12])(d, code, size, IntPtr.Zero, shader);
        public static int CreatePixelShader(IntPtr d, void* code, IntPtr size, IntPtr* shader)
            => ((delegate* unmanaged[Stdcall]<IntPtr, void*, IntPtr, IntPtr, IntPtr*, int>)V(d)[15])(d, code, size, IntPtr.Zero, shader);
        public static int CreateBlendState(IntPtr d, D3D11_BLEND_DESC* desc, IntPtr* state)
            => ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_BLEND_DESC*, IntPtr*, int>)V(d)[20])(d, desc, state);
        public static int CreateDepthStencilState(IntPtr d, D3D11_DEPTH_STENCIL_DESC* desc, IntPtr* state)
            => ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_DEPTH_STENCIL_DESC*, IntPtr*, int>)V(d)[21])(d, desc, state);
        public static int CreateRasterizerState(IntPtr d, D3D11_RASTERIZER_DESC* desc, IntPtr* state)
            => ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_RASTERIZER_DESC*, IntPtr*, int>)V(d)[22])(d, desc, state);
        public static int CreateSamplerState(IntPtr d, D3D11_SAMPLER_DESC* desc, IntPtr* state)
            => ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_SAMPLER_DESC*, IntPtr*, int>)V(d)[23])(d, desc, state);

        // ID3D11DeviceContext
        public static void VSSetConstantBuffers(IntPtr c, uint slot, uint n, IntPtr* bufs)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)V(c)[7])(c, slot, n, bufs);
        public static void PSSetShaderResources(IntPtr c, uint slot, uint n, IntPtr* views)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)V(c)[8])(c, slot, n, views);
        public static void PSSetShader(IntPtr c, IntPtr shader)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)V(c)[9])(c, shader, IntPtr.Zero, 0);
        public static void PSSetSamplers(IntPtr c, uint slot, uint n, IntPtr* samplers)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)V(c)[10])(c, slot, n, samplers);
        public static void VSSetShader(IntPtr c, IntPtr shader)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)V(c)[11])(c, shader, IntPtr.Zero, 0);
        public static void DrawIndexed(IntPtr c, uint count, uint start, int baseVertex)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int, void>)V(c)[12])(c, count, start, baseVertex);
        public static void Draw(IntPtr c, uint count, uint start)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void>)V(c)[13])(c, count, start);
        public static int Map(IntPtr c, IntPtr res, uint sub, uint type, uint flags, D3D11_MAPPED_SUBRESOURCE* mapped)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)V(c)[14])(c, res, sub, type, flags, mapped);
        public static void Unmap(IntPtr c, IntPtr res, uint sub)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)V(c)[15])(c, res, sub);
        public static void PSSetConstantBuffers(IntPtr c, uint slot, uint n, IntPtr* bufs)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)V(c)[16])(c, slot, n, bufs);
        public static void IASetInputLayout(IntPtr c, IntPtr layout)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)V(c)[17])(c, layout);
        public static void IASetVertexBuffers(IntPtr c, uint slot, uint n, IntPtr* bufs, uint* strides, uint* offsets)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, uint*, uint*, void>)V(c)[18])(c, slot, n, bufs, strides, offsets);
        public static void IASetIndexBuffer(IntPtr c, IntPtr buf, uint format, uint offset)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, void>)V(c)[19])(c, buf, format, offset);
        public static void DrawIndexedInstanced(IntPtr c, uint perInstance, uint instances, uint start, int baseVertex, uint startInstance)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, int, uint, void>)V(c)[20])(c, perInstance, instances, start, baseVertex, startInstance);
        public static void IASetPrimitiveTopology(IntPtr c, uint topology)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, void>)V(c)[24])(c, topology);
        public static void VSSetShaderResources(IntPtr c, uint slot, uint n, IntPtr* views)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)V(c)[25])(c, slot, n, views);
        public static void VSSetSamplers(IntPtr c, uint slot, uint n, IntPtr* samplers)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)V(c)[26])(c, slot, n, samplers);
        public static void OMSetRenderTargets(IntPtr c, uint n, IntPtr* rtvs, IntPtr dsv)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, IntPtr, void>)V(c)[33])(c, n, rtvs, dsv);
        public static void OMSetBlendState(IntPtr c, IntPtr state, float* factor, uint mask)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float*, uint, void>)V(c)[35])(c, state, factor, mask);
        public static void OMSetDepthStencilState(IntPtr c, IntPtr state, uint stencilRef)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)V(c)[36])(c, state, stencilRef);
        public static void RSSetState(IntPtr c, IntPtr state)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)V(c)[43])(c, state);
        public static void RSSetViewports(IntPtr c, uint n, D3D11_VIEWPORT* vps)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D11_VIEWPORT*, void>)V(c)[44])(c, n, vps);
        public static void RSSetScissorRects(IntPtr c, uint n, D3D11_RECT* rects)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D11_RECT*, void>)V(c)[45])(c, n, rects);
        public static void CopySubresourceRegion(IntPtr c, IntPtr dst, uint dstSub, uint x, uint y, uint z, IntPtr src, uint srcSub, D3D11_BOX* box)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, D3D11_BOX*, void>)V(c)[46])(c, dst, dstSub, x, y, z, src, srcSub, box);
        public static void CopyResource(IntPtr c, IntPtr dst, IntPtr src)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)V(c)[47])(c, dst, src);
        public static void UpdateSubresource(IntPtr c, IntPtr res, uint sub, D3D11_BOX* box, void* data, uint rowPitch, uint depthPitch)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, D3D11_BOX*, void*, uint, uint, void>)V(c)[48])(c, res, sub, box, data, rowPitch, depthPitch);
        public static void ClearRenderTargetView(IntPtr c, IntPtr rtv, float* color)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float*, void>)V(c)[50])(c, rtv, color);
        public static void ClearDepthStencilView(IntPtr c, IntPtr dsv, uint flags, float depth, byte stencil)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, float, byte, void>)V(c)[53])(c, dsv, flags, depth, stencil);
        public static void GenerateMips(IntPtr c, IntPtr srv)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)V(c)[54])(c, srv);
        public static void Flush(IntPtr c) => ((delegate* unmanaged[Stdcall]<IntPtr, void>)V(c)[111])(c);

        // IDXGIFactory2 / IDXGISwapChain1
        public static int CreateSwapChainForCoreWindow(IntPtr f, IntPtr device, IntPtr window, DXGI_SWAP_CHAIN_DESC1* desc, IntPtr output, IntPtr* swap)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, DXGI_SWAP_CHAIN_DESC1*, IntPtr, IntPtr*, int>)V(f)[16])(f, device, window, desc, output, swap);
        public static int CreateSwapChainForHwnd(IntPtr f, IntPtr device, IntPtr hwnd, DXGI_SWAP_CHAIN_DESC1* desc, IntPtr fullscreen, IntPtr output, IntPtr* swap)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, DXGI_SWAP_CHAIN_DESC1*, IntPtr, IntPtr, IntPtr*, int>)V(f)[15])(f, device, hwnd, desc, fullscreen, output, swap);
        public static int GetParent(IntPtr o, in Guid iid, out IntPtr parent)
        {
            IntPtr r;
            fixed (Guid* g = &iid)
            {
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)V(o)[6])(o, g, &r);
                parent = r;
                return hr;
            }
        }
        public static int GetAdapter(IntPtr dxgiDevice, out IntPtr adapter)   // IDXGIDevice::GetAdapter
        {
            IntPtr r;
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)V(dxgiDevice)[7])(dxgiDevice, &r);
            adapter = r;
            return hr;
        }
        public static int Present(IntPtr s, uint sync, uint flags) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int>)V(s)[8])(s, sync, flags);
        public static int GetBuffer(IntPtr s, uint index, in Guid iid, out IntPtr buf)
        {
            IntPtr r;
            fixed (Guid* g = &iid)
            {
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, IntPtr*, int>)V(s)[9])(s, index, g, &r);
                buf = r;
                return hr;
            }
        }
        public static int ResizeBuffers(IntPtr s, uint count, uint w, uint h, uint format, uint flags)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, uint, int>)V(s)[13])(s, count, w, h, format, flags);

        public static readonly Guid IID_ID3D11Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        public static readonly Guid IID_IDXGIDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        public static readonly Guid IID_IDXGIFactory2 = new Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    }
}
