using Android.App;
using Android.Runtime;
using Avalonia.Android;
using ClientApplication = PocketEngine.Client.Avalonia.App;

namespace PocketEngine.Client.Android;

[Application]
public sealed class AndroidApp(IntPtr javaReference, JniHandleOwnership transfer)
    : AvaloniaAndroidApplication<ClientApplication>(javaReference, transfer)
{
    // Keep the startup entry point concrete; the Android host uses dynamic JNI
    // registration after generated marshal methods failed on the reference phone.
    public override void OnCreate()
    {
        double elapsed = OperatingSystem.IsAndroidVersionAtLeast(24)
            ? global::Android.OS.SystemClock.ElapsedRealtime() - global::Android.OS.Process.StartElapsedRealtime : 0;
        global::PocketEngine.Client.Avalonia.StartupTrace.Initialize(elapsed);
        // A release APK cannot receive files into its private folder, so card art ships inside the APK, and the external
        // files folder (Android/data/<app>/files, writable with adb push) can hold other art or content such as the table-contract ruleset.
        global::PocketEngine.Client.Avalonia.HostFolders.PackagedArtwork = "avares://PocketEngine.Client.Android/Assets/Art/";
        global::PocketEngine.Client.Avalonia.HostFolders.External = GetExternalFilesDir(null)?.AbsolutePath;
        // "Remove animations" in the accessibility settings sets every animation scale of the system to 0.
        global::PocketEngine.Client.Avalonia.ClientHost.DeviceReducesMotion = () =>
            global::Android.Provider.Settings.Global.GetFloat(ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1) == 0;
        global::PocketEngine.Client.Avalonia.DeckCodeHost.Scan = MainActivity.ScanAsync;
        global::PocketEngine.Client.Avalonia.ClientHost.KeepScreenOn = MainActivity.KeepScreenOn;
        global::PocketEngine.Client.Avalonia.ClientHost.HearNetwork = HearNetwork;
        global::PocketEngine.Client.Avalonia.StartupTrace.Mark("catalog-reader-early-request");
        _ = PocketEngine.App.PreparedMatchCatalog.PrepareReaderAsync();
#if VERIFY_MOTION_TRIAL
        ClientApplication.ViewFactoryOverride = ResourceProbe.MotionTrialHost.CreateRoot;
#elif VERIFY_RESOURCE_WORKLOAD
        ClientApplication.ViewFactoryOverride = ResourceProbe.ResourceWorkloadBridge.CreateRoot;
#endif
        base.OnCreate();
        global::PocketEngine.Client.Avalonia.StartupTrace.Mark("android-application-created");
    }

    private global::Android.Net.Wifi.WifiManager.MulticastLock? _hearing;
    /// <summary>Android's name for this speaks of multicast; it also covers what is sent to every device, which is how a guest looks for a match.</summary>
    private void HearNetwork(bool on)
    {
        try
        {
            if (_hearing == null)
            {
                if (!on || GetSystemService(WifiService) is not global::Android.Net.Wifi.WifiManager wifi || wifi.CreateMulticastLock("PocketEngine") is not { } hearing) return;
                hearing.SetReferenceCounted(false);
                _hearing = hearing;
            }
            if (on) _hearing.Acquire(); else if (_hearing.IsHeld) _hearing.Release();
        }
        catch (Java.Lang.Exception error) { global::Android.Util.Log.Warn("PocketEngine", "A match hosted here may be found by its code alone: " + error); }
    }
}
