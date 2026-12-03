using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Windows.Widgets.Providers;
using WinRT;

internal static class Program
{
    private static readonly Guid ProviderId = new("5cb4c33c-c895-4cc2-9d12-66dc45d462a2");

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject([MarshalAs(UnmanagedType.LPStruct)] Guid classId,
        [MarshalAs(UnmanagedType.IUnknown)] object factory, uint context, uint flags, out uint registration);

    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint registration);

    [MTAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--check") return Check(args[1]);

        ComWrappersSupport.InitializeComWrappers();
        using var provider = new WidgetProvider();
        var factory = new ProviderFactory(provider);
        Marshal.ThrowExceptionForHR(CoRegisterClassObject(ProviderId, factory, 4, 1, out uint registration));
        try
        {
            do { Thread.Sleep(TimeSpan.FromSeconds(30)); } while (!provider.IsIdle);
        }
        finally
        {
            CoRevokeClassObject(registration);
            GC.KeepAlive(factory);
        }
        return 0;
    }

    private static int Check(string report)
    {
        var now = new DateTime(2026, 11, 23, 16, 18, 0);
        var today = new ScheduleDay(now.Date, new string('+', 32) + "----~" + new string('+', 11), now, "Тест");
        var rendered = Card.Data(RegionSelection.Default, today, null, now);
        using var data = JsonDocument.Parse(rendered);
        using var template = JsonDocument.Parse(Card.Template);
        var card = data.RootElement;
        var description = card.GetProperty("description").GetString();
        var image = card.GetProperty("image").GetString();
        const string prefix = "data:image/png;base64,";
        if (description.Contains("16:00 – 18:00") || !description.Contains("Наступний інтервал 18:00 – 18:30, можливе заживлення") ||
            !description.Contains("з 00:00 до 24:00") || !image.StartsWith(prefix, StringComparison.Ordinal) ||
            template.RootElement.GetProperty("body").GetArrayLength() != 1 ||
            template.RootElement.GetProperty("body")[0].GetProperty("type").GetString() != "Image")
            return 1;
        using var offline = JsonDocument.Parse(Card.Data(RegionSelection.Default, null, null, now));
        if (!offline.RootElement.GetProperty("description").GetString().Contains("Наступний інтервал невідомий")) return 2;
        var utc = new DateTimeOffset(2026, 11, 23, 14, 18, 0, TimeSpan.Zero);
        var hours = Enumerable.Range(1, 24).ToDictionary(hour => hour.ToString(), hour => hour == 17 ? "first" : "yes");
        var fallback = JsonSerializer.Serialize(new { lastUpdated = utc, fact = new { data = new Dictionary<long, object>
            { [utc.ToUnixTimeSeconds()] = new { GPV12 = hours } } } });
        if (Schedule.ParseFallback(fallback, 12, utc)?.Cells.Substring(32, 2) != "-+" ||
            Schedule.ParseFallback(fallback, 12, utc.AddHours(3)) != null) return 3;
        var pixels = Convert.FromBase64String(image[prefix.Length..]);
        using var buffer = new MemoryStream(pixels);
        using var graphic = new Bitmap(buffer);
        using var crossedBuffer = new MemoryStream(LockGraphic.Render(today.Cells, now.TimeOfDay.TotalMinutes, "18:00 – 18:30", '-'));
        using var crossed = new Bitmap(crossedBuffer);
        int marker = LockGraphic.TrackLeft + (int)(LockGraphic.TrackWidth * now.TimeOfDay.TotalMinutes / 1440);
        int top = LockGraphic.TrackTop;
        if (graphic.Width != LockGraphic.Width || graphic.GetPixel(marker, top - 8).A < 225 ||
            graphic.GetPixel(LockGraphic.TrackLeft + 60, top + 10).A < 210 ||
            graphic.GetPixel(marker + 16, top + 10).A != 64 ||
            graphic.GetPixel(0, 0).A != 0 || graphic.GetPixel(graphic.Width - 1, graphic.Height - 1).A != 0) return 4;
        int slashPixels = 0;
        for (int y = 0; y < graphic.Height; y++)
            for (int x = 0; x < graphic.Width; x++)
            {
                var pixel = graphic.GetPixel(x, y);
                if (pixel.A != 0 && (pixel.R != pixel.G || pixel.G != pixel.B)) return 5;
                if (y < top - 12 && pixel.A == 0 && crossed.GetPixel(x, y).A > 170) slashPixels++;
            }
        if (slashPixels == 0) return 6;

        File.WriteAllText(report, description);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(report)!, "timeline-preview.png"), pixels);
        using var picker = new Bitmap(320, 320);
        using var canvas = Graphics.FromImage(picker);
        canvas.Clear(Color.FromArgb(19, 28, 44));
        canvas.InterpolationMode = InterpolationMode.HighQualityBicubic;
        const int previewWidth = 282;
        int previewHeight = graphic.Height * previewWidth / graphic.Width;
        canvas.DrawImage(graphic, (picker.Width - previewWidth) / 2, (picker.Height - previewHeight) / 2, previewWidth, previewHeight);
        picker.Save(Path.ChangeExtension(report, ".png"), ImageFormat.Png);
        return 0;
    }
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("00000001-0000-0000-C000-000000000046")]
internal interface IClassFactory
{
    [PreserveSig]
    int CreateInstance(IntPtr outer, ref Guid type, out IntPtr value);

    [PreserveSig]
    int LockServer(bool locked);
}

[ComVisible(true)]
internal sealed class ProviderFactory(WidgetProvider provider) : IClassFactory
{
    public int CreateInstance(IntPtr outer, ref Guid type, out IntPtr value)
    {
        value = IntPtr.Zero;
        if (outer != IntPtr.Zero) return unchecked((int)0x80040110);

        var unknown = IntPtr.Zero;
        try
        {
            unknown = MarshalInspectable<IWidgetProvider>.FromManaged(provider);
            return Marshal.QueryInterface(unknown, in type, out value);
        }
        catch (Exception error) { return Marshal.GetHRForException(error); }
        finally { if (unknown != IntPtr.Zero) Marshal.Release(unknown); }
    }

    public int LockServer(bool locked) { return 0; }
}
