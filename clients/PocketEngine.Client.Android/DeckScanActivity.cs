using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Client.DeckCodes;
using Intent = Android.Content.Intent;

[assembly: UsesPermission(global::Android.Manifest.Permission.Camera)]
// Without a camera the app installs all the same, and opens pictures of codes.
[assembly: UsesFeature("android.hardware.camera.any", Required = false)]
[assembly: UsesFeature("android.hardware.camera", Required = false)]
[assembly: UsesFeature("android.hardware.camera.autofocus", Required = false)]

namespace PocketEngine.Client.Android;

/// <summary>
/// The camera over the game until it reads a deck's code, or that of a match nearby, or the player goes back (Milestone 8 B5). An activity of its own, so the camera has its surface and the game is
/// paused behind it. The permission is asked for here, at the first scan. No frame is kept.
/// </summary>
[Activity(Exported = false, ScreenOrientation = ScreenOrientation.Portrait, Theme = "@android:style/Theme.Black.NoTitleBar")]
public sealed class DeckScanActivity : Activity, TextureView.ISurfaceTextureListener
{
    private const string TitleText = "title", HintText = "hint", OtherText = "other", BackText = "back", CodeText = "code", FailureText = "failure", MatchText = "match";
    private TextureView _preview = null!;
    private TextView _status = null!;
    private View _guide = null!;
    private DeckCodeCamera? _camera;
    private int _frames;
    private bool _shown, _done;
    // On the camera's thread: a deck was read, so the frames that still arrive are not.
    private bool _found, _forMatch;
    private readonly System.Diagnostics.Stopwatch _open = System.Diagnostics.Stopwatch.StartNew();
    private long _first, _slowest;

    internal static Intent Ask(Context context, DeckCodeScanTexts texts) => new Intent(context, typeof(DeckScanActivity))
        .PutExtra(TitleText, texts.Title)!.PutExtra(HintText, texts.Hint)!.PutExtra(OtherText, texts.NoDeck)!.PutExtra(BackText, texts.Back)!.PutExtra(MatchText, texts.ForMatch)!;

    /// <summary>What this screen gave back; the player's own Back gives nothing.</summary>
    internal static DeckCodeScan Answer(Intent? result) =>
        new(result?.GetStringExtra(CodeText), (DeckCodeScanFailure)(result?.GetIntExtra(FailureText, 0) ?? 0));

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        Title = Intent?.GetStringExtra(TitleText);
        _forMatch = Intent?.GetBooleanExtra(MatchText, false) == true;
        float dp = Resources!.DisplayMetrics!.Density;
        var root = new SquareGuideLayout(this);
        // The preview is as wide as the screen; the guide is its centre square, which the reader gets.
        _preview = new TextureView(this) { SurfaceTextureListener = this };
        _guide = new View(this);
        Guide(Color.White);
        root.AddView(_preview); root.AddView(_guide);
        _status = new TextView(this) { Text = Intent?.GetStringExtra(HintText), TextSize = 18, Gravity = GravityFlags.Center, AccessibilityLiveRegion = AccessibilityLiveRegion.Polite };
        _status.SetTextColor(Color.White);
        _status.SetPadding((int)(16 * dp), (int)(12 * dp), (int)(16 * dp), (int)(12 * dp));
        var back = new Button(this) { Text = Intent?.GetStringExtra(BackText) };
        back.SetMinimumHeight((int)(52 * dp));
        back.Click += (_, _) => Finish();
        var foot = new LinearLayout(this) { Orientation = Orientation.Vertical };
        foot.SetBackgroundColor(Color.Argb(190, 0, 0, 0));
        foot.AddView(_status, Wide()); foot.AddView(back, Wide());
        var screen = new FrameLayout(this);
        screen.AddView(root, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        screen.AddView(foot, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom));
        // Newer Android draws under the system's bars: the button stays above them.
        screen.SetFitsSystemWindows(true);
        SetContentView(screen);

        static LinearLayout.LayoutParams Wide() => new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
    }

    protected override void OnResume()
    {
        base.OnResume();
        _shown = true;
        if (Allowed) Open(); else if (!_asked) { _asked = true; RequestPermissions([global::Android.Manifest.Permission.Camera], 1); }
    }
    private bool _asked;

    protected override void OnPause()
    {
        _shown = false;
        CloseCamera();
        base.OnPause();
    }

    private bool Allowed => CheckSelfPermission(global::Android.Manifest.Permission.Camera) == Permission.Granted;

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        // An empty answer is a question that was interrupted, and is asked again next time.
        if (Allowed) Open(); else if (grantResults.Length > 0) Fail(DeckCodeScanFailure.NotAllowed); else Finish();
    }

    private void Open()
    {
        if (!_shown || _camera != null || !_preview.IsAvailable) return;
        _camera = new DeckCodeCamera(this, OnFrame, () => RunOnUiThread(() => Fail(DeckCodeScanFailure.NoCamera)));
        try { _camera.Open(_preview.SurfaceTexture!); }
        // The camera is in use, turned off by a policy, or gone.
        catch (Exception error) when (error is Java.Lang.Exception) { global::Android.Util.Log.Warn("PocketEngine", "The camera did not open: " + error.GetType().Name); Fail(DeckCodeScanFailure.NoCamera); }
    }

    private void CloseCamera() { _camera?.Dispose(); _camera = null; }

    // On the camera's thread. Most frames are searched at half size only, which is quicker and finds all but small codes. The first ones always are: the thorough search
    // took 2 s of a scan on the Moto G Power, on a picture taken before the code was in view.
    private void OnFrame(byte[] gray, int side)
    {
        if (_found) return;
        long began = _open.ElapsedMilliseconds;
        if (_frames == 0) _first = began;
        var read = DeckCodeReader.Read(gray, side, side, quick: _frames++ % 4 != 3, limit: TimeSpan.FromSeconds(1));
        bool deck = read.Text != null && DeckCodeScanTexts.Accepts(read.Text, _forMatch);
        _slowest = Math.Max(_slowest, _open.ElapsedMilliseconds - began);
        if (deck)
        {
            _found = true;
            global::Android.Util.Log.Info("PocketEngine", $"Deck code read after {_open.ElapsedMilliseconds} ms: first frame at {_first} ms, {_frames} frames, the slowest {_slowest} ms.");
        }
        RunOnUiThread(() =>
        {
            if (_done) return;
            if (deck) { Give(new Intent().PutExtra(CodeText, read.Text)!); return; }
            Guide(read.Stage == DeckCodeStage.NoMarks ? Color.White : Color.Orange);
            if (read.Text != null) _status.Text = Intent?.GetStringExtra(OtherText);
        });
    }

    private void Fail(DeckCodeScanFailure failure) { if (!_done) Give(new Intent().PutExtra(FailureText, (int)failure)!); }

    private void Give(Intent result)
    {
        _done = true;
        if (result.HasExtra(CodeText)) _guide.PerformHapticFeedback(FeedbackConstants.LongPress);
        SetResult(Result.Ok, result);
        Finish();
    }

    private void Guide(Color color)
    {
        var line = new global::Android.Graphics.Drawables.GradientDrawable();
        line.SetStroke((int)(3 * Resources!.DisplayMetrics!.Density), color);
        _guide.Background = line;
    }

    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height) { if (Allowed) Open(); }
    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface) { CloseCamera(); return true; }
    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) { }
    public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }

    /// <summary>A 9:16 picture over the whole width, or as high as the window where that is less, and the guide on its centre square.</summary>
    private sealed class SquareGuideLayout(Context context) : ViewGroup(context)
    {
        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            int width = MeasureSpec.GetSize(widthMeasureSpec), height = MeasureSpec.GetSize(heightMeasureSpec);
            SetMeasuredDimension(width, height);
            var (wide, high) = Picture(width, height);
            GetChildAt(0)!.Measure(MeasureSpec.MakeMeasureSpec(wide, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(high, MeasureSpecMode.Exactly));
            GetChildAt(1)!.Measure(MeasureSpec.MakeMeasureSpec(wide, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(wide, MeasureSpecMode.Exactly));
        }

        protected override void OnLayout(bool changed, int l, int t, int r, int b)
        {
            for (int k = 0; k < 2; k++)
            {
                var child = GetChildAt(k)!;
                int left = (r - l - child.MeasuredWidth) / 2, top = (b - t - child.MeasuredHeight) / 2;
                child.Layout(left, top, left + child.MeasuredWidth, top + child.MeasuredHeight);
            }
        }

        // On a tablet a picture as wide as the screen would push the guide under the text.
        private static (int, int) Picture(int width, int height) => width <= height * 0.7 ? (width, width * 16 / 9) : ((int)(height * 0.7), (int)(height * 0.7) * 16 / 9);
    }
}
