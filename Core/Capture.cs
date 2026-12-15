using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media;
using WinRT;

namespace StarTrail;

record GameWindow(nint Handle,int Pid,string Name)
{
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern bool IsIconic(nint h);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] internal static extern bool GetWindowRect(nint h,out Rect rect);
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left,Top,Right,Bottom; }
    // A minimized game still owns its window. Only a visible window is eligible for capture.
    public bool Alive => Handle!=0 && GetWindowThreadProcessId(Handle,out uint id)>0 && id==Pid;
    public bool Visible => Alive && IsWindowVisible(Handle) && !IsIconic(Handle);
    public bool Foreground => GetForegroundWindow()==Handle && Visible;
    public static List<GameWindow> All(IGameModule module)
    {
        var list=new List<GameWindow>();
        foreach(var p in Process.GetProcesses()) using(p)
        {
            try {
                if(p.Id==Environment.ProcessId||!module.Accepts(p.ProcessName))continue;
                var h=p.MainWindowHandle;
                if(h==0||!IsWindowVisible(h))continue;
                string title=module.TracksQuests?"":Dialogue.Short(p.MainWindowTitle,54);
                if(title==""&&!module.TracksQuests)continue;
                list.Add(new(h,p.Id,(title==""?"":title+"  ·  ")+$"{p.ProcessName}  ·  {p.Id}"));
            } catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException){}
        }
        return list;
    }
    public override string ToString()=>Name;
}

record FrameData(byte[] Pixels,int Width,int Height)
{
    public Scene? Decode()=>Lens.Read(Pixels,Width,Height);
    public BitmapSource Preview(bool mask)
    {
        byte[] pixels=(byte[])Pixels.Clone();
        if(mask) for(int row=Height*7/10;row<Height;row++) Array.Clear(pixels,row*Width*4,Width*36/100*4);
        var raw=BitmapSource.Create(Width,Height,96,96,PixelFormats.Bgr32,null,pixels,Width*4);
        double scale=Math.Min(1,1920.0/Width);
        BitmapSource result=scale==1 ? raw : new TransformedBitmap(raw,new ScaleTransform(scale,scale));
        result.Freeze();
        return result;
    }
    public static string Jpeg(BitmapSource bitmap)
    {
        var encoder=new JpegBitmapEncoder{QualityLevel=89};
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var s=new MemoryStream();
        encoder.Save(s);
        return "data:image/jpeg;base64,"+Convert.ToBase64String(s.ToArray());
    }
}

// Bind Windows Graphics Capture to the selected window only. Never fall back to desktop capture.
sealed class Capture : IDisposable
{
    [ComImport,Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ItemInterop { nint CreateForWindow(nint hwnd, in Guid iid); }
    [DllImport("d3d11")] static extern int D3D11CreateDevice(nint adapter,int driver,nint module,uint flags,nint levels,uint count,uint sdk,out nint device,out int level,out nint context);
    [DllImport("d3d11")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi,out nint device);
    static IDirect3DDevice Device()
    {
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0,1,0,32,0,0,7,out var device,out _,out var context));
        nint dxgi=0,wrapped=0;
        try{
            Guid g=new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device,in g,out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi,out wrapped));
            return MarshalInterface<IDirect3DDevice>.FromAbi(wrapped);
        } finally {
            if(wrapped!=0) Marshal.Release(wrapped);
            if(dxgi!=0) Marshal.Release(dxgi);
            Marshal.Release(context);Marshal.Release(device);
        }
    }
    static GraphicsCaptureItem For(nint h)
    {
        var api=GraphicsCaptureItem.As<ItemInterop>();
        Guid id=new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        nint ptr=api.CreateForWindow(h,in id);
        try { return GraphicsCaptureItem.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
    }
    readonly IDirect3DDevice device;
    readonly GraphicsCaptureItem item;
    readonly Direct3D11CaptureFramePool pool;
    readonly GraphicsCaptureSession session;
    readonly Windows.Graphics.SizeInt32 size;
    VideoFrame? region;
    bool hasRead;
    public bool Throttled {get;}
    public nint Handle{get;}
    public Capture(nint handle, bool allowThrottle=true)
    {
        if(!GraphicsCaptureSession.IsSupported())throw new Notice(Ui.T("这台电脑未启用 Windows 窗口捕获。"));
        Handle=handle;item=For(handle);size=item.Size;
        if(size.Width<200||size.Height<120||size.Width*(long)size.Height>40000000) throw new Notice(Ui.T("请恢复游戏窗口后重试。"));
        device=Device();
        try {
            pool=Direct3D11CaptureFramePool.CreateFreeThreaded(device,DirectXPixelFormat.B8G8R8A8UIntNormalized,1,size);
            session=pool.CreateCaptureSession(item);
            // Slow the producer, not just our polling. Older builds use one-shot sessions.
            if(allowThrottle && OperatingSystem.IsWindowsVersionAtLeast(10,0,26100)){
                try {
                    session.MinUpdateInterval=TimeSpan.FromSeconds(1);
                    Throttled=session.MinUpdateInterval>=TimeSpan.FromMilliseconds(500);
                } catch(Exception ex) when(ex is COMException or ArgumentException or NotImplementedException or NotSupportedException) {}
            }
            session.IsCursorCaptureEnabled=false;session.StartCapture();
        } catch {session?.Dispose();pool?.Dispose();device.Dispose();throw;}
    }
    public async Task<FrameData> Read(CancellationToken ct,bool lensOnly=false)
    {
        // A newly opened session has only fresh frames. Later reads drop any stale queued one.
        if(hasRead)pool.TryGetNextFrame()?.Dispose();
        hasRead=true;
        for(int i=0;i<70;i++)
        {
            await Task.Delay(24,ct);
            using var frame=pool.TryGetNextFrame();
            if(frame==null)continue;
            int w=frame.ContentSize.Width,h=frame.ContentSize.Height;
            if(w!=size.Width||h!=size.Height)throw new Notice(Ui.T("游戏分辨率改变，正在重连画面。"));
            if(lensOnly){
                int rw=Math.Min(w,Lens.ScanWidth),rh=Math.Min(h,Lens.ScanHeight);
                var bounds=new BitmapBounds {X=0,Y=(uint)(h-rh),Width=(uint)rw,Height=(uint)rh};
                // Crop in the native frame API before allocating any managed pixel array.
                using var source=VideoFrame.CreateWithDirect3D11Surface(frame.Surface);
                region??=new VideoFrame(BitmapPixelFormat.Bgra8,rw,rh,BitmapAlphaMode.Premultiplied);
                await source.CopyToAsync(region,bounds,null);
                ct.ThrowIfCancellationRequested();
                return Pixels(region.SoftwareBitmap,rw,rh);
            }
            using var copy=await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
            ct.ThrowIfCancellationRequested();
            return Pixels(copy,w,h);
        }
        throw new Notice(Ui.T("未取得新画面，请使用窗口化全屏，恢复游戏后重试。"));
    }
    static FrameData Pixels(SoftwareBitmap bitmap,int w,int h){
        byte[] bytes=new byte[w*h*4];
        bitmap.CopyToBuffer(bytes.AsBuffer());
        return new(bytes,w,h);
    }
    public void Dispose(){session.Dispose();pool.Dispose();region?.Dispose();device.Dispose();}
}
