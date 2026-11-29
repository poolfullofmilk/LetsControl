using System.Diagnostics;

namespace LetsControl.Data.Helpers;

public static class PictureRate
{
    // The Most Frames A Second, And The Least Kept Even
    public const int Most = 100;
    private const int LeastEven = 90;

    static PictureRate()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static int For(int refreshRate)
    {
        // Every Frame Up To 100, Else An Even Share Of 90
        var hertz = Math.Max(1, refreshRate);
        var even = hertz / (int)Math.Ceiling(hertz / (double)Most);
        return even >= LeastEven || hertz <= Most ? even : Most;
    }

    private static bool SelfTestPasses()
    {
        return For(60) == 60
            && For(75) == 75
            && For(100) == 100
            && For(120) == 100
            && For(144) == 100
            && For(165) == 100
            && For(180) == 90
            && For(240) == 100
            && For(360) == 90
            && For(0) == 1;
    }
}
