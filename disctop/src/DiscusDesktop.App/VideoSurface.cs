using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Windows.Graphics.DirectX.Direct3D11;

namespace DiscusDesktop.App;

/// <summary>A picture that Windows' video player draws into and WPF shows like any other image, so menus and controls can lie over
/// it. One texture on the graphics card is opened twice: the player writes it through Direct3D 11, and WPF reads it through
/// Direct3D 9, the only kind it knows. The numbers in <see cref="Call"/> are the places of the methods in d3d11.h, dxgi.h and
/// d3d9.h. For the UI thread only.</summary>
internal sealed unsafe class VideoSurface : IDisposable
{
    private static readonly Guid DxgiSurface = new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec"), DxgiResource = new("035f3ab4-482e-4e50-b41f-8a7f8bd8960b");

    private nint _device11, _context11, _direct9, _device9, _texture11, _texture9, _surface9;

    public D3DImage Image { get; } = new();

    /// <summary>What the player writes each frame to.</summary>
    public IDirect3DSurface Target { get; private set; } = null!;

    /// <exception cref="COMException">This PC's graphics cannot do it.</exception>
    public VideoSurface(int width, int height)
    {
        try
        {
            Make((uint)width, (uint)height);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Make(uint width, uint height)
    {
        const uint bgra = 0x20; // D3D11_CREATE_DEVICE_BGRA_SUPPORT
        Check(D3D11CreateDevice(0, 1, 0, bgra, 0, 0, 7, out _device11, out _, out _context11));
        var wanted = new Texture2D
        {
            Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = 87 /* B8G8R8A8_UNORM */, SampleCount = 1,
            BindFlags = 0x8 | 0x20 /* shader resource, render target */, MiscFlags = 0x2 /* shared */,
        };
        nint made;
        Check(((delegate* unmanaged[Stdcall]<nint, Texture2D*, void*, nint*, int>)Call(_device11, 5))(_device11, &wanted, null, &made));
        _texture11 = made;

        nint resource = 0, shared;
        Check(Marshal.QueryInterface(_texture11, in DxgiResource, out resource));
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Call(resource, 8))(resource, &shared));
        }
        finally
        {
            Marshal.Release(resource);
        }

        Check(Direct3DCreate9Ex(32, out _direct9));
        var present = new Present { Windowed = 1, SwapEffect = 1 /* discard */, Width = 1, Height = 1, Window = GetDesktopWindow() };
        nint device;
        const uint flags = 0x40 | 0x4 | 0x2; // hardware vertex processing, multithreaded, keep the floating point unit as it is
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, nint, uint, Present*, void*, nint*, int>)Call(_direct9, 20))(
            _direct9, 0, 1, present.Window, flags, &present, null, &device));
        _device9 = device;
        nint texture;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, uint, nint*, nint*, int>)Call(_device9, 23))(
            _device9, width, height, 1, 1 /* render target */, 21 /* A8R8G8B8 */, 0, &texture, &shared));
        _texture9 = texture;
        nint surface;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Call(_texture9, 18))(_texture9, 0, &surface));
        _surface9 = surface;

        Check(Marshal.QueryInterface(_texture11, in DxgiSurface, out var dxgi));
        try
        {
            Check(CreateDirect3D11SurfaceFromDXGISurface(dxgi, out var target));
            Target = WinRT.MarshalInterface<IDirect3DSurface>.FromAbi(target);
            Marshal.Release(target);
        }
        finally
        {
            Marshal.Release(dxgi);
        }

        Image.IsFrontBufferAvailableChanged += (_, _) => Attach(); // back from sleep or the lock screen
        Attach();
    }

    private void Attach()
    {
        if (_surface9 == 0 || !Image.IsFrontBufferAvailable)
            return;
        Image.Lock();
        Image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, _surface9, enableSoftwareFallback: true);
        Image.AddDirtyRect(new Int32Rect(0, 0, Image.PixelWidth, Image.PixelHeight));
        Image.Unlock();
    }

    /// <summary>Has <paramref name="draw"/> write to <see cref="Target"/>, and shows it.</summary>
    public void Draw(Action<IDirect3DSurface> draw)
    {
        if (_surface9 == 0)
            return;
        draw(Target);
        ((delegate* unmanaged[Stdcall]<nint, void>)Call(_context11, 111))(_context11); // Flush: the other side reads it next
        if (!Image.IsFrontBufferAvailable)
            return;
        Image.Lock();
        Image.AddDirtyRect(new Int32Rect(0, 0, Image.PixelWidth, Image.PixelHeight));
        Image.Unlock();
    }

    public void Dispose()
    {
        if (_surface9 != 0)
        {
            Image.Lock();
            Image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, 0);
            Image.Unlock();
        }
        (Target as IDisposable)?.Dispose();
        foreach (var held in new[] { _surface9, _texture9, _device9, _direct9, _texture11, _context11, _device11 })
            if (held != 0)
                Marshal.Release(held);
        _surface9 = _texture9 = _device9 = _direct9 = _texture11 = _context11 = _device11 = 0;
    }

    private static void* Call(nint on, int method) => (*(void***)on)[method];

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [StructLayout(LayoutKind.Sequential)]
    private struct Texture2D
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Present
    {
        public uint Width, Height, Format, Count, SampleType, SampleQuality, SwapEffect;
        public nint Window;
        public int Windowed, AutoDepth;
        public uint DepthFormat, Flags, Refresh, Interval;
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint levelCount, uint sdk,
        out nint device, out int level, out nint context);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11SurfaceFromDXGISurface(nint surface, out nint made);

    [DllImport("d3d9.dll")]
    private static extern int Direct3DCreate9Ex(uint sdk, out nint made);

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();
}
