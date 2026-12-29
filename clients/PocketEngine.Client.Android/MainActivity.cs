using Android.App;
using Android.Content.PM;
using Avalonia.Android;
using PocketEngine.Client.Avalonia;

// For a match with someone on the same network, which is the only thing the game connects to.
[assembly: UsesPermission(global::Android.Manifest.Permission.Internet)]
// Hears those who look for a match while this phone hosts one (AndroidApp.HearNetwork). Android grants both without asking.
[assembly: UsesPermission(global::Android.Manifest.Permission.ChangeWifiMulticastState)]

namespace PocketEngine.Client.Android;

[Activity(
#if VERIFY_MOTION_TRIAL
    Label = "Motion trial",
#else
    Label = "Pocket Engine",
#endif
    Theme = "@style/Theme.AppCompat.DayNight.NoActionBar", MainLauncher = true, Exported = true, ScreenOrientation = ScreenOrientation.Portrait,
    // A change of the window's size (split screen, a free-form window, a fold) also changes these two; without them Android would make the activity again,
    // and with it the table, which loses a card being carried.
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode)]
// Android 16 ignores the portrait lock on screens at least 600 dp wide unless the activity asks to keep it (honoured up to target SDK 36).
[Property("android.window.PROPERTY_COMPAT_ALLOW_RESTRICTED_RESIZABILITY", Value = "true")]
public sealed class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(global::Android.OS.Bundle? savedInstanceState)
    {
        global::PocketEngine.Client.Avalonia.StartupTrace.Mark("android-activity-create-enter");
        base.OnCreate(savedInstanceState);
        global::PocketEngine.Client.Avalonia.StartupTrace.Mark("android-activity-create-exit");
#if VERIFY_ACTIVITY_RECREATION
        int count = Interlocked.Increment(ref _created);
        global::Android.Util.Log.Info("PocketEngineHostCheck", $"Created activity {count}; saved state: {savedInstanceState != null}");
        if (count == 1)
            new global::Android.OS.Handler(global::Android.OS.Looper.MainLooper!).PostDelayed(Recreate, 2000);
#endif
    }
    // ---- Deck codes (Milestone 8 B5) ----

    private const int ScanRequest = 0x5C4E;
    private static WeakReference<MainActivity>? _shown;
    private static TaskCompletionSource<DeckCodeScan>? _scan;

    /// <summary>Opens the camera's screen over the game and gives back what it read.</summary>
    internal static Task<DeckCodeScan> ScanAsync(DeckCodeScanTexts texts)
    {
        if (_shown?.TryGetTarget(out var activity) != true || activity!.PackageManager?.HasSystemFeature(PackageManager.FeatureCameraAny) != true)
            return Task.FromResult(new DeckCodeScan(null, DeckCodeScanFailure.NoCamera));
        _scan?.TrySetResult(new(null));
        _scan = new(TaskCreationOptions.RunContinuationsAsynchronously);
        activity.StartActivityForResult(DeckScanActivity.Ask(activity, texts), ScanRequest);
        return _scan.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, global::Android.Content.Intent? data)
    {
        if (requestCode != ScanRequest) { base.OnActivityResult(requestCode, resultCode, data); return; }
        _scan?.TrySetResult(DeckScanActivity.Answer(data));
        _scan = null;
    }

    // ---- Playing with someone nearby (Milestone 11 N3) ----

    private static bool _screenOn;

    /// <summary>Keeps the screen on, also when Android makes this activity again. UI thread.</summary>
    internal static void KeepScreenOn(bool on)
    {
        _screenOn = on;
        if (_shown?.TryGetTarget(out var activity) == true) activity.ApplyScreenOn();
    }
    private void ApplyScreenOn()
    {
        if (_screenOn) Window?.AddFlags(global::Android.Views.WindowManagerFlags.KeepScreenOn); else Window?.ClearFlags(global::Android.Views.WindowManagerFlags.KeepScreenOn);
    }

    protected override void OnPause()
    {
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => global::PocketEngine.Client.Avalonia.App.SetSurfaceActive(false));
        base.OnPause();
    }
    protected override void OnResume()
    {
        base.OnResume();
        _shown = new(this);
        ApplyScreenOn();
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => global::PocketEngine.Client.Avalonia.App.SetSurfaceActive(true));
    }
    protected override void OnNewIntent(global::Android.Content.Intent? intent)
    {
        base.OnNewIntent(intent);
#if VERIFY_RESOURCE_WORKLOAD
        if (intent?.GetStringExtra("pocketengine.verify.resources") is { } command)
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => ResourceProbe.ResourceWorkloadBridge.Request(command),
                global::Avalonia.Threading.DispatcherPriority.Background);
#endif
#if VERIFY_MOTION_TRIAL
        if (intent?.GetStringExtra("pocketengine.verify.motion") is { } motion)
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => ResourceProbe.MotionTrialHost.Request(motion),
                global::Avalonia.Threading.DispatcherPriority.Background);
#endif
        if (intent?.HasExtra("pocketengine.diagnostics.resources") == true)
        {
            bool enabled = intent.GetBooleanExtra("pocketengine.diagnostics.resources", false);
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => global::PocketEngine.Client.Avalonia.App.SetResourceSampling(enabled),
                global::Avalonia.Threading.DispatcherPriority.Background);
        }
        // Milestone 4 B0: frame intervals during publication bursts and drags, as PocketEngine.Perf lines (diagnostic runs only).
        if (intent?.HasExtra("pocketengine.diagnostics.frames") == true)
        {
            bool enabled = intent.GetBooleanExtra("pocketengine.diagnostics.frames", false);
            // The table is laid out below the status bar: the tap targets it reports are moved by where its view is on the screen.
            int[] origin = new int[2];
            Window?.DecorView?.FindViewById(global::Android.Resource.Id.Content)?.GetLocationOnScreen(origin);
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                global::PocketEngine.Client.Avalonia.ClientPerf.ScreenOffset = (origin[0], origin[1]);
                global::PocketEngine.Client.Avalonia.ClientPerf.FramesEnabled = enabled;
            }, global::Avalonia.Threading.DispatcherPriority.Background);
        }
#if VERIFY_ACTIVITY_RECREATION
        if (intent?.GetBooleanExtra("pocketengine.verify.recreate", false) == true)
        { global::Android.Util.Log.Info("PocketEngineHostCheck", "Recreating requested live activity"); Recreate(); }
#endif
    }
#if VERIFY_ACTIVITY_RECREATION
    private static int _created;
    protected override void OnDestroy()
    {
        global::Android.Util.Log.Info("PocketEngineHostCheck", "Destroyed activity");
        base.OnDestroy();
    }
#endif
}
