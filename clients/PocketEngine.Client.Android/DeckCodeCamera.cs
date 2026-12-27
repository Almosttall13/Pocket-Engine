using Android.Content;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Views;
using Java.Util.Concurrent;

namespace PocketEngine.Client.Android;

/// <summary>The rear camera: a preview on a surface, and the centre square of each frame in grey, on the camera's own thread.</summary>
internal sealed class DeckCodeCamera(Context context, Action<byte[], int> frame, Action failed) : IDisposable
{
    private readonly CameraManager _manager = (CameraManager)context.GetSystemService(Context.CameraService)!;
    private readonly HandlerThread _thread = new("deck-code-camera");
    private Handler? _handler;
    private volatile CameraDevice? _device;
    private volatile CameraCaptureSession? _session;
    private ImageReader? _reader;
    private Surface? _preview;
    private byte[] _square = [];
    private volatile bool _closed;
    // On the camera's thread: the system still owes an answer to OpenCamera.
    private volatile bool _opening;

    /// <summary>Opens the camera. The permission has been given. The texture must be shown at 9:16 in portrait.</summary>
    public void Open(SurfaceTexture texture)
    {
        _thread.Start();
        _handler = new Handler(_thread.Looper!);
        string? id = _manager.GetCameraIdList().FirstOrDefault(c =>
            _manager.GetCameraCharacteristics(c).Get(CameraCharacteristics.LensFacing!) is Java.Lang.Integer facing && facing.IntValue() == (int)LensFacing.Back);
        if (id == null) { failed(); return; }
        var characteristics = _manager.GetCameraCharacteristics(id);
        var map = (StreamConfigurationMap)characteristics.Get(CameraCharacteristics.ScalerStreamConfigurationMap!)!;
        // 16:9 and no larger than 1080p: its centre square gives a version-9 code about 15 pixels a module when it fills the guide.
        var size = map.GetOutputSizes((int)ImageFormatType.Yuv420888)!
            .Where(s => s.Width <= 1920 && s.Width * 9 == s.Height * 16).MaxBy(s => s.Width);
        if (size == null) { failed(); return; }
        int[] focus = (int[]?)characteristics.Get(CameraCharacteristics.ControlAfAvailableModes!) ?? [];
        texture.SetDefaultBufferSize(size.Width, size.Height);
        _preview = new Surface(texture);
        _reader = ImageReader.NewInstance(size.Width, size.Height, ImageFormatType.Yuv420888, 2);
        _reader.SetOnImageAvailableListener(new ImageListener(OnImage), _handler);
        _opening = true;
        _manager.OpenCamera(id, new DeviceCallback(this, focus.Contains((int)ControlAFMode.ContinuousPicture)), _handler);
    }

    private void OnImage(ImageReader reader)
    {
        // The newest frame: those that arrived during the last read are dropped.
        using var image = reader.AcquireLatestImage();
        if (image == null || _closed) return;
        try
        {
            var plane = image.GetPlanes()![0];
            var buffer = plane.Buffer!;
            int side = Math.Min(image.Width, image.Height), left = (image.Width - side) / 2, top = (image.Height - side) / 2;
            if (_square.Length != side * side) _square = new byte[side * side];
            // Straight from the camera's memory: ByteBuffer.Get copies its whole array argument over to Java and back on every call, which took 3 s a frame.
            nint start = buffer.GetDirectBufferAddress();
            for (int y = 0; y < side; y++)
                System.Runtime.InteropServices.Marshal.Copy(start + (top + y) * plane.RowStride + left, _square, y * side, side);
            frame(_square, side);
        }
        finally { image.Close(); }
    }

    private void Start(CameraDevice device, bool continuousFocus)
    {
        _device = device;
        var request = device.CreateCaptureRequest(CameraTemplate.Preview)!;
        request.AddTarget(_preview!);
        request.AddTarget(_reader!.Surface!);
        if (continuousFocus) request.Set(CaptureRequest.ControlAfMode!, Java.Lang.Integer.ValueOf((int)ControlAFMode.ContinuousPicture));
        var started = new SessionCallback(session =>
        {
            if (_closed) return;
            _session = session;
            Try(() => session.SetRepeatingRequest(request.Build()!, null, _handler));
        }, failed);
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            device.CreateCaptureSession(new SessionConfiguration((int)SessionType.Regular, [new(_preview!), new(_reader.Surface!)], new HandlerExecutor(_handler!), started));
        else
#pragma warning disable CA1422, CS0618 // The only call before Android 9.
            device.CreateCaptureSession([_preview!, _reader.Surface!], started, _handler);
#pragma warning restore CA1422, CS0618
    }

    /// <summary>Lets go of the camera at once. The rest waits for a frame being read, on the camera's thread: waiting here would hold up the game.</summary>
    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _session?.Close();
        _device?.Close();
        if (_handler == null) return;
        _handler.Post(() =>
        {
            _reader?.Close();
            _preview?.Release();
            if (!_opening) _thread.QuitSafely();
        });
    }

    /// <summary>The camera answered. One that was left before that is closed here, and the thread that waited for it ends.</summary>
    private bool Answered(CameraDevice camera)
    {
        _opening = false;
        if (!_closed) return true;
        camera.Close();
        _thread.QuitSafely();
        return false;
    }

    private sealed class ImageListener(Action<ImageReader> arrived) : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        public void OnImageAvailable(ImageReader? reader) { if (reader != null) arrived(reader); }
    }

    private sealed class DeviceCallback(DeckCodeCamera owner, bool continuousFocus) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera)
        {
            if (owner.Answered(camera)) owner.Try(() => owner.Start(camera, continuousFocus));
        }
        // Another app took the camera.
        public override void OnDisconnected(CameraDevice camera) { if (owner.Answered(camera)) { camera.Close(); owner.Fail(); } }
        public override void OnError(CameraDevice camera, CameraError error)
        {
            if (owner.Answered(camera)) { camera.Close(); owner.Fail(); }
        }
    }

    private void Fail() => failed();

    /// <summary>The camera can go away between two calls (another app, a policy): that ends the scan, not the app.</summary>
    private void Try(Action step)
    {
        try { step(); }
        catch (Java.Lang.Exception error)
        {
            global::Android.Util.Log.Warn("PocketEngine", "The camera stopped: " + error.GetType().Name);
            if (!_closed) failed();
        }
    }

    private sealed class SessionCallback(Action<CameraCaptureSession> ready, Action refused) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session) => ready(session);
        public override void OnConfigureFailed(CameraCaptureSession session) => refused();
    }

    private sealed class HandlerExecutor(Handler handler) : Java.Lang.Object, IExecutor
    {
        public void Execute(Java.Lang.IRunnable? command) { if (command != null) handler.Post(command); }
    }
}
