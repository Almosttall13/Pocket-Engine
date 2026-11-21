using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    // A diagnostic mode, separate from performance sampling: forced collection here is
    // an observation, never a production resource-management strategy or a timing sample.
    private static void CheckGdiInspection(CardDatabase cards)
    {
        using var process = Process.GetCurrentProcess();
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }
            .Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        var samples = new List<object>();
        var dialogs = new List<WeakReference>();
        uint Gdi() => InspectionGetGuiResources(process.Handle, 0);
        void Sample(string location, int batch, int ownerDpi, int dialogDpi, bool collected,
            Rectangle ownerBounds = default, Rectangle dialogBounds = default)
        {
            var sample = new { Location = location, Batch = batch, OwnerDpi = ownerDpi, DialogDpi = dialogDpi,
                OwnerBounds = ownerBounds, DialogBounds = dialogBounds,
                Collected = collected, Gdi = Gdi(), LiveDialogs = dialogs.Count(reference => reference.IsAlive) };
            samples.Add(sample);
            Console.WriteLine(JsonSerializer.Serialize(sample));
        }
        void Collect()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Application.DoEvents();
        }
        // Reproduce the profile's offscreen owner first, then exercise each available
        // monitor without changing display settings or claiming a missing topology.
        var locations = new[] { (Name: "profile-offscreen", Position: new Point(-32000, -32000)) }
            .Concat(Screen.AllScreens.Select((screen, index) =>
                (Name: $"screen-{index}", Position: screen.WorkingArea.Location + new Size(20, 20))));
        foreach (var location in locations)
        {
            using var artwork = new LocalCardArtwork(Path.Combine("data", "images"));
            RunWindow(cards, rules, decks, form =>
            {
                form.Location = location.Position;
                Application.DoEvents();
                OpenBattlefield(form);
                var hand = Find<HandControl>(form, "Hand");
                hand.SelectedIndex = 0;
                int dialogDpi = 0;
                Rectangle dialogBounds = default;
                CheckFullArtwork(form, null, dialog => { dialogDpi = dialog.DeviceDpi; dialogBounds = dialog.Bounds; });
                Collect();
                Sample(location.Name, 0, form.DeviceDpi, dialogDpi, true, form.Bounds, dialogBounds);
                for (int batch = 1; batch <= 3; batch++)
                {
                    for (int index = 0; index < 10; index++)
                    {
                        hand.SelectedIndex = index % hand.Items.Count;
                        CheckFullArtwork(form, null, dialog =>
                        {
                            dialogs.Add(new WeakReference(dialog));
                            dialogDpi = dialog.DeviceDpi;
                            dialogBounds = dialog.Bounds;
                        });
                        Require(!Application.OpenForms.Cast<Form>().Any(window => window.Name == "CardArtworkWindow"),
                            "each enlarged window closes before the next inspection");
                    }
                    Sample(location.Name, batch, form.DeviceDpi, dialogDpi, false, form.Bounds, dialogBounds);
                    Collect();
                    Sample(location.Name, batch, form.DeviceDpi, dialogDpi, true, form.Bounds, dialogBounds);
                    Require(dialogs.All(reference => !reference.IsAlive), "closed artwork dialogs are not retained");
                }
            }, artwork: artwork);
            WaitFor(() => artwork.MemoryUsage.OutstandingImages == 0 && artwork.MemoryUsage.ActiveRequests == 0,
                "inspection artwork ownership to drain");
            artwork.Dispose();
            Require(artwork.MemoryUsage.TotalBytes == 0, "inspection provider releases tracked image ownership");
            Collect();
            Sample(location.Name + "-closed", 3, 0, 0, true);
        }
        string? output = Environment.GetEnvironmentVariable("POCKET_GDI_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllText(output, JsonSerializer.Serialize(new { SchemaVersion = 1, Completed = true,
                CapturedUtc = DateTimeOffset.UtcNow, Runtime = RuntimeInformation.FrameworkDescription,
                OS = RuntimeInformation.OSDescription, HighDpiMode = Application.HighDpiMode.ToString(),
                Screens = Screen.AllScreens.Select(screen => new { screen.Bounds, screen.WorkingArea }).ToArray(), Samples = samples },
                new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine("ok - repeated inspection releases dialogs and tracked images; GDI samples reported separately");
    }

    [DllImport("user32.dll", EntryPoint = "GetGuiResources")]
    private static extern uint InspectionGetGuiResources(IntPtr process, uint flags);
}
