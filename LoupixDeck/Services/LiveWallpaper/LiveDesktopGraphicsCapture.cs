#if WINDOWS
using System.Runtime.InteropServices;
using SkiaSharp;

namespace LoupixDeck.Services.LiveWallpaper;

/// <summary>
/// Windows.Graphics.Capture of one HWND, including a Wallpaper Engine DX11 child.
/// Never activates or focuses the source window.
/// </summary>
internal static class LiveDesktopGraphicsCapture
{
    private static readonly object Gate = new();
    private static IntPtr _device;
    private static IntPtr _context;
    private static IntPtr _winrtDevice;
    private static Session _session;

    public static bool TryCapture(IntPtr hwnd, SKBitmap destination, out string failure)
    {
        failure = null;
        if (hwnd == IntPtr.Zero)
        {
            failure = "hwnd is zero";
            return false;
        }

        if ((GetWindowLong(hwnd, -16) & 0x40000000) != 0)
        {
            failure = "CreateForWindow rejected child hwnd hr=0x80070057";
            return false;
        }

        lock (Gate)
        {
            try
            {
                EnsureDevice(out failure);
                if (failure != null) return false;

                if (_session == null || _session.Hwnd != hwnd)
                {
                    _session?.Dispose();
                    _session = Session.Start(hwnd, _winrtDevice, out failure);
                    if (_session == null) return false;
                }

                if (!_session.TryRead(destination, out failure))
                    return false;

                return LiveDesktopCapture.HasVisiblePixels(destination);
            }
            catch (Exception ex)
            {
                failure = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }
    }

    private static void EnsureDevice(out string failure)
    {
        failure = null;
        if (_device != IntPtr.Zero && _winrtDevice != IntPtr.Zero) return;

        int hr = RoInitialize(1);
        if (hr < 0 && hr != unchecked((int)0x80010106))
        {
            failure = "RoInitialize hr=0x" + hr.ToString("X8");
            return;
        }

        hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7,
            out _device, out _, out _context);
        if (hr < 0 || _device == IntPtr.Zero)
        {
            failure = "D3D11CreateDevice hr=0x" + hr.ToString("X8");
            return;
        }

        Guid dxgiId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        hr = Marshal.QueryInterface(_device, in dxgiId, out IntPtr dxgi);
        if (hr < 0 || dxgi == IntPtr.Zero)
        {
            failure = "IDXGIDevice hr=0x" + hr.ToString("X8");
            return;
        }

        try
        {
            hr = CreateDirect3D11DeviceFromDXGIDevice(dxgi, out _winrtDevice);
            if (hr < 0 || _winrtDevice == IntPtr.Zero)
                failure = "CreateDirect3D11DeviceFromDXGIDevice hr=0x" + hr.ToString("X8");
        }
        finally
        {
            Marshal.Release(dxgi);
        }
    }

    private sealed class Session : IDisposable
    {
        public IntPtr Hwnd { get; }
        private readonly IDirect3D11CaptureFramePool _pool;
        private readonly IGraphicsCaptureSession _capture;
        private SKBitmap _last;

        private Session(IntPtr hwnd, IDirect3D11CaptureFramePool pool, IGraphicsCaptureSession capture)
        {
            Hwnd = hwnd;
            _pool = pool;
            _capture = capture;
        }

        public static Session Start(IntPtr hwnd, IntPtr winrtDevice, out string failure)
        {
            failure = null;
            if (!GetClientRect(hwnd, out RECT client))
            {
                failure = "GetClientRect failed";
                return null;
            }

            int width = Math.Max(1, client.Right - client.Left);
            int height = Math.Max(1, client.Bottom - client.Top);

            Guid interopId = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
            int hr = GetActivationFactory("Windows.Graphics.Capture.GraphicsCaptureItem", interopId, out IntPtr factoryPtr);
            if (hr < 0 || factoryPtr == IntPtr.Zero)
            {
                failure = "GraphicsCaptureItem factory hr=0x" + hr.ToString("X8");
                return null;
            }

            IGraphicsCaptureItem item;
            try
            {
                var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factoryPtr);
                Guid itemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
                hr = interop.CreateForWindow(hwnd, ref itemId, out IntPtr itemPtr);
                if (hr < 0 || itemPtr == IntPtr.Zero)
                {
                    failure = "CreateForWindow hr=0x" + hr.ToString("X8");
                    return null;
                }

                item = (IGraphicsCaptureItem)Marshal.GetObjectForIUnknown(itemPtr);
                Marshal.Release(itemPtr);
            }
            finally
            {
                Marshal.Release(factoryPtr);
            }

            hr = GetActivationFactory("Windows.Graphics.Capture.Direct3D11CaptureFramePool",
                new Guid("589B103F-6BBC-5DF5-A991-02E28B3B66D5"), out IntPtr poolFactoryPtr);
            if (hr < 0 || poolFactoryPtr == IntPtr.Zero)
            {
                failure = "FramePool factory hr=0x" + hr.ToString("X8");
                return null;
            }

            IDirect3D11CaptureFramePool pool;
            try
            {
                var statics = (IDirect3D11CaptureFramePoolStatics2)Marshal.GetObjectForIUnknown(poolFactoryPtr);
                var device = (IDirect3DDevice)Marshal.GetObjectForIUnknown(winrtDevice);
                var size = new SizeInt32 { Width = width, Height = height };
                hr = statics.CreateFreeThreaded(device, 87, 2, size, out pool);
                if (hr < 0 || pool == null)
                {
                    failure = "CreateFreeThreaded hr=0x" + hr.ToString("X8");
                    return null;
                }
            }
            finally
            {
                Marshal.Release(poolFactoryPtr);
            }

            hr = pool.CreateCaptureSession(item, out IGraphicsCaptureSession session);
            if (hr < 0 || session == null)
            {
                failure = "CreateCaptureSession hr=0x" + hr.ToString("X8");
                return null;
            }

            hr = session.StartCapture();
            if (hr < 0)
            {
                failure = "StartCapture hr=0x" + hr.ToString("X8");
                return null;
            }

            return new Session(hwnd, pool, session);
        }

        public bool TryRead(SKBitmap destination, out string failure)
        {
            failure = null;
            IDirect3D11CaptureFrame frame = null;
            for (int attempt = 0; attempt < 8 && frame == null; attempt++)
            {
                int hr = _pool.TryGetNextFrame(out frame);
                if (hr < 0)
                {
                    failure = "TryGetNextFrame hr=0x" + hr.ToString("X8");
                    return false;
                }

                if (frame == null)
                    Thread.Sleep(15);
            }

            if (frame == null)
            {
                if (_last != null)
                {
                    Copy(_last, destination, 0);
                    return true;
                }

                failure = "Graphics Capture produced no frame";
                return false;
            }

            try
            {
                int hr = frame.get_Surface(out IDirect3DSurface surface);
                if (hr < 0 || surface == null)
                {
                    failure = "get_Surface hr=0x" + hr.ToString("X8");
                    return false;
                }

                IntPtr surfacePtr = Marshal.GetIUnknownForObject(surface);
                try
                {
                    Guid accessId = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
                    hr = Marshal.QueryInterface(surfacePtr, in accessId, out IntPtr accessPtr);
                    if (hr < 0)
                    {
                        failure = "IDirect3DDxgiInterfaceAccess hr=0x" + hr.ToString("X8");
                        return false;
                    }

                    try
                    {
                        var access = (IDirect3DDxgiInterfaceAccess)Marshal.GetObjectForIUnknown(accessPtr);
                        Guid textureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                        hr = access.GetInterface(ref textureId, out IntPtr texturePtr);
                        if (hr < 0 || texturePtr == IntPtr.Zero)
                        {
                            failure = "GetInterface texture hr=0x" + hr.ToString("X8");
                            return false;
                        }

                        try
                        {
                            if (!CopyTexture(texturePtr, destination, out failure))
                                return false;
                        }
                        finally
                        {
                            Marshal.Release(texturePtr);
                        }
                    }
                    finally
                    {
                        Marshal.Release(accessPtr);
                    }
                }
                finally
                {
                    Marshal.Release(surfacePtr);
                }

                _last?.Dispose();
                _last = destination.Copy();
                return true;
            }
            finally
            {
                if (frame is IClosable closable)
                    closable.Close();
            }
        }

        public void Dispose()
        {
            try { (_capture as IClosable)?.Close(); } catch { /* session already closed */ }
            try { (_pool as IClosable)?.Close(); } catch { /* pool already closed */ }
            _last?.Dispose();
            _last = null;
        }
    }

    private static bool CopyTexture(IntPtr texturePtr, SKBitmap destination, out string failure)
    {
        failure = null;
        var texture = (ID3D11Texture2D)Marshal.GetObjectForIUnknown(texturePtr);
        texture.GetDesc(out D3D11_TEXTURE2D_DESC desc);
        if (desc.Width <= 0 || desc.Height <= 0)
        {
            failure = "capture texture is empty";
            return false;
        }

        var stagingDesc = desc;
        stagingDesc.MipLevels = 1;
        stagingDesc.ArraySize = 1;
        stagingDesc.SampleDescCount = 1;
        stagingDesc.SampleDescQuality = 0;
        stagingDesc.Usage = 3;
        stagingDesc.BindFlags = 0;
        stagingDesc.CPUAccessFlags = 0x20000;
        stagingDesc.MiscFlags = 0;

        var device = (ID3D11Device)Marshal.GetObjectForIUnknown(_device);
        int hr = device.CreateTexture2D(ref stagingDesc, IntPtr.Zero, out IntPtr stagingPtr);
        if (hr < 0 || stagingPtr == IntPtr.Zero)
        {
            failure = "CreateTexture2D hr=0x" + hr.ToString("X8");
            return false;
        }

        try
        {
            var context = (ID3D11DeviceContext)Marshal.GetObjectForIUnknown(_context);
            context.CopyResource(stagingPtr, texturePtr);
            hr = context.Map(stagingPtr, 0, 1, 0, out D3D11_MAPPED_SUBRESOURCE mapped);
            if (hr < 0 || mapped.Data == IntPtr.Zero)
            {
                failure = "Map hr=0x" + hr.ToString("X8");
                return false;
            }

            try
            {
                using var source = new SKBitmap(new SKImageInfo(desc.Width, desc.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                int rowBytes = desc.Width * 4;
                for (int y = 0; y < desc.Height; y++)
                {
                    IntPtr src = mapped.Data + y * mapped.RowPitch;
                    IntPtr dst = source.GetPixels() + y * rowBytes;
                    CopyMemory(dst, src, (UIntPtr)rowBytes);
                }

                Copy(source, destination, LiveDesktopCapture.ClampCropLeftPercent(
                    LiveDesktopCapture.CurrentCropLeftPercent));
                return true;
            }
            finally
            {
                context.Unmap(stagingPtr, 0);
            }
        }
        finally
        {
            Marshal.Release(stagingPtr);
        }
    }

    private static void Copy(SKBitmap source, SKBitmap destination, int cropLeftPercent)
    {
        int cropX = 0;
        int cropW = source.Width;
        LiveDesktopCapture.TrimLeft(ref cropX, ref cropW, cropLeftPercent);
        using var canvas = new SKCanvas(destination);
        canvas.Clear(SKColors.Black);
        canvas.DrawBitmap(source,
            new SKRect(cropX, 0, cropX + cropW, source.Height),
            new SKRect(0, 0, destination.Width, destination.Height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }

    private static int GetActivationFactory(string className, Guid iid, out IntPtr factory)
    {
        factory = IntPtr.Zero;
        int hr = WindowsCreateString(className, className.Length, out IntPtr hstring);
        if (hr < 0) return hr;
        try
        {
            return RoGetActivationFactory(hstring, ref iid, out factory);
        }
        finally
        {
            WindowsDeleteString(hstring);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SizeInt32
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public int Width;
        public int Height;
        public int MipLevels;
        public int ArraySize;
        public int Format;
        public int SampleDescCount;
        public int SampleDescQuality;
        public int Usage;
        public int BindFlags;
        public int CPUAccessFlags;
        public int MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public IntPtr Data;
        public int RowPitch;
        public int DepthPitch;
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, ref Guid iid, out IntPtr result);
        [PreserveSig] int CreateForMonitor(IntPtr monitor, ref Guid iid, out IntPtr result);
    }

    [ComImport, Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IGraphicsCaptureItem
    {
    }

    [ComImport, Guid("A37624AB-8D5F-4650-9D3E-9EAE3D9BC670"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IDirect3DDevice
    {
    }

    [ComImport, Guid("589B103F-6BBC-5DF5-A991-02E28B3B66D5"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IDirect3D11CaptureFramePoolStatics2
    {
        [PreserveSig] int CreateFreeThreaded(IDirect3DDevice device, int pixelFormat, int buffers, SizeInt32 size,
            out IDirect3D11CaptureFramePool pool);
    }

    [ComImport, Guid("24EB6D22-1975-422E-82E7-780DBD8DDF24"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IDirect3D11CaptureFramePool
    {
        [PreserveSig] int CreateCaptureSession(IGraphicsCaptureItem item, out IGraphicsCaptureSession session);
        [PreserveSig] int TryGetNextFrame(out IDirect3D11CaptureFrame frame);
    }

    [ComImport, Guid("814E42A9-F70F-4AD7-939B-FDDCC6EB880D"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IGraphicsCaptureSession
    {
        [PreserveSig] int StartCapture();
    }

    [ComImport, Guid("FA50C623-38DA-4B32-ACF3-FA9734AD800E"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IDirect3D11CaptureFrame
    {
        [PreserveSig] int get_Surface(out IDirect3DSurface surface);
    }

    [ComImport, Guid("0BF4A146-13C1-4694-BEE3-7ABF15EAF586"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IDirect3DSurface
    {
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        [PreserveSig] int GetInterface(ref Guid iid, out IntPtr result);
    }

    [ComImport, Guid("30D5A829-7FA4-4026-83BB-D75BAE4EA99E"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IClosable
    {
        [PreserveSig] int Close();
    }

    [ComImport, Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11Device
    {
        void Slot3();
        void Slot4();
        [PreserveSig] int CreateTexture2D(ref D3D11_TEXTURE2D_DESC desc, IntPtr initialData, out IntPtr texture);
    }

    [ComImport, Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11DeviceContext
    {
        void Slot3(); void Slot4(); void Slot5(); void Slot6();
        void Slot7(); void Slot8(); void Slot9(); void Slot10(); void Slot11(); void Slot12(); void Slot13();
        [PreserveSig] int Map(IntPtr resource, uint subresource, int mapType, uint flags, out D3D11_MAPPED_SUBRESOURCE mapped);
        void Unmap(IntPtr resource, uint subresource);
        void Slot16(); void Slot17(); void Slot18(); void Slot19(); void Slot20(); void Slot21(); void Slot22();
        void Slot23(); void Slot24(); void Slot25(); void Slot26(); void Slot27(); void Slot28(); void Slot29();
        void Slot30(); void Slot31(); void Slot32(); void Slot33(); void Slot34(); void Slot35(); void Slot36();
        void Slot37(); void Slot38(); void Slot39(); void Slot40(); void Slot41(); void Slot42(); void Slot43();
        void Slot44(); void Slot45(); void Slot46();
        void CopyResource(IntPtr destination, IntPtr source);
    }

    [ComImport, Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11Texture2D
    {
        void Slot3(); void Slot4(); void Slot5(); void Slot6(); void Slot7(); void Slot8(); void Slot9();
        void GetDesc(out D3D11_TEXTURE2D_DESC desc);
    }

    [DllImport("combase.dll")]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        IntPtr featureLevels, uint featureLevelsCount, uint sdkVersion,
        out IntPtr device, out int featureLevel, out IntPtr context);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
    private static extern void CopyMemory(IntPtr dest, IntPtr src, UIntPtr count);
}
#endif
