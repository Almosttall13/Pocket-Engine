using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using PocketEngine.Client.DeckCodes;
using Stopwatch = System.Diagnostics.Stopwatch;

[assembly: UsesPermission(Android.Manifest.Permission.Camera)]
[assembly: UsesFeature("android.hardware.camera", Required = false)]

namespace PocketEngine.Client.CameraTrial;

[Activity(Name = "org.pocketengine.client.cameratrial.MainActivity", Label = "Camera trial", MainLauncher = true, Exported = true, ScreenOrientation = ScreenOrientation.Portrait,
    Theme = "@android:style/Theme.Black.NoTitleBar")]
public sealed class CameraTrialActivity : Activity, TextureView.ISurfaceTextureListener
{
    private TextureView _preview = null!;
    private TextView _status = null!, _count = null!;
    private View _guide = null!;
    private TrialLog _log = null!;
    private DeckCodeCamera? _camera;
    // `am start ... --ez replay true`: the saved frames are read and timed first, and the camera waits for that.
    private Task _replay = Task.CompletedTask;
    private bool _shown;
    private int _frames;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        _log = new TrialLog(GetExternalFilesDir(null)!.AbsolutePath);
        if (Intent?.GetBooleanExtra("replay", false) == true) _replay = Task.Run(_log.Replay);
        int width = Resources!.DisplayMetrics!.WidthPixels;
        float dp = Resources.DisplayMetrics.Density;
        var root = new FrameLayout(this);
        // The preview is as wide as the screen; the guide is the centre square that the reader gets.
        _preview = new TextureView(this) { SurfaceTextureListener = this };
        root.AddView(_preview, new FrameLayout.LayoutParams(width, width * 16 / 9, GravityFlags.Center));
        _guide = new View(this);
        Guide(Color.White);
        root.AddView(_guide, new FrameLayout.LayoutParams(width, width, GravityFlags.Center));
        _status = Text(20);
        _status.Text = "Point the camera at a deck code.";
        root.AddView(_status, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom));
        _count = Text(16);
        _count.Text = "Codes read: 0";
        root.AddView(_count, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top));
        SetContentView(root);

        TextView Text(int size)
        {
            var text = new TextView(this) { TextSize = size, Gravity = GravityFlags.Center };
            text.SetTextColor(Color.White);
            text.SetBackgroundColor(Color.Argb(170, 0, 0, 0));
            text.SetPadding((int)(16 * dp), (int)(20 * dp), (int)(16 * dp), (int)(20 * dp));
            return text;
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        _shown = true;
        if (CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted) Open();
        else RequestPermissions([Android.Manifest.Permission.Camera], 1);
    }

    protected override void OnPause()
    {
        _shown = false;
        _camera?.Dispose();
        _camera = null;
        base.OnPause();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        // Given: OnResume follows and opens the camera.
        if (grantResults is not [Permission.Granted]) _status.Text = "The trial needs the camera. Allow it in the app's settings.";
    }

    private void Open()
    {
        if (!_shown || _camera != null || !_preview.IsAvailable) return;
        if (!_replay.IsCompleted) { _preview.PostDelayed(Open, 500); return; }
        _camera = new DeckCodeCamera(this, OnFrame, _log.Write, message => RunOnUiThread(() => _status.Text = message));
        _camera.Open(_preview.SurfaceTexture!);
    }

    // On the camera's thread.
    private void OnFrame(byte[] gray, int side)
    {
        var watch = Stopwatch.StartNew();
        var result = DeckCodeReader.Read(gray, side, side, quick: _frames++ % 3 != 0);
        bool fresh = _log.Record(result, gray, side, watch.Elapsed.TotalMilliseconds);
        int codes = _log.Codes;
        RunOnUiThread(() =>
        {
            Guide(result.Stage switch { DeckCodeStage.Read => Color.LimeGreen, DeckCodeStage.NotDecoded => Color.Orange, _ => Color.White });
            if (!fresh) return;
            _count.Text = $"Codes read: {codes}";
            _status.Text = DeckCodePayload.TryParse(result.Text!, out var deck)
                ? $"Deck {codes}: {deck!.Pokemon.Count} Pokémon, {deck.Trainers.Count} Trainers, {deck.Energy.Count} Energy types"
                : "A QR code, but not a deck.";
            _guide.PerformHapticFeedback(FeedbackConstants.LongPress);
        });
    }

    private void Guide(Color color)
    {
        var line = new Android.Graphics.Drawables.GradientDrawable();
        line.SetStroke((int)(3 * Resources!.DisplayMetrics!.Density), color);
        _guide.Background = line;
    }

    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height)
    {
        if (CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted) Open();
    }
    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface) { _camera?.Dispose(); _camera = null; return true; }
    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) { }
    public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }
}
