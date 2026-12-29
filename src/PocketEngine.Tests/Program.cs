namespace PocketEngine.Tests;

/// <summary>The test runner's entry point. It holds no tests and lists none: every static class in this assembly that offers tests is found by <see cref="TestRunner.RegisterDiscovered"/>.</summary>
public static class Program
{
    public static int Main(string[] args)
    {
        PocketEngine.Effects.EffectRunner.VerifyProducts = true; // a primitive may only record the kinds of result it declares (what the loader's reference checks rely on)
        if (args.SequenceEqual(new[] { "--d16-spike" })) return D16Spike.Run();
        if (args is ["--lan-guest", var port]) return LanMatchTests.PlayAsGuest(int.Parse(port, System.Globalization.CultureInfo.InvariantCulture));
        TestRunner.RegisterDiscovered(typeof(Program).Assembly);
        return TestRunner.RunAll(args);
    }
}
