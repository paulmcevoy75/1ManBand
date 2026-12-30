namespace OneManBand.Core;

// Decides when the small "leave a tip" card may appear. It only ever opens a web page.
public static class TipReminder
{
    public const string Text = "1ManBand is free, and made by one guitar maker. If it's helping your playing, you can leave a tip.";
    public static readonly int[] Amounts = [5, 10, 20];
    private const int DaysBeforeAsking = 5;

    public static string Link(int? dollars = null) =>
        "https://paypal.me/paulmcevoyguitars" + (dollars is { } d ? $"/{d}USD" : "");

    // Call when a take is recorded or a video is exported, so just opening the app doesn't count.
    public static void CountUse(AppSettings s, DateTime now)
    {
        if (s.LastDayUsed?.Date == now.Date) return;
        s.LastDayUsed = now.Date;
        s.DaysUsed++;
        s.Save();
    }

    public static bool ShouldShow(AppSettings s, DateTime now) =>
        !s.TipNeverAgain && s.DaysUsed >= DaysBeforeAsking && (s.TipNotBefore == null || now >= s.TipNotBefore);

    public static void MaybeLater(AppSettings s, DateTime now) { s.TipNotBefore = now.AddMonths(2); s.Save(); }
    public static void NeverAgain(AppSettings s) { s.TipNeverAgain = true; s.Save(); }
}
