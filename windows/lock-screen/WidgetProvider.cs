using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Windows.Widgets.Providers;

internal sealed class WidgetProvider : IWidgetProvider, IDisposable
{
    private readonly ConcurrentDictionary<string, byte> active = new();
    private readonly SemaphoreSlim update = new(1);
    private readonly Timer timer;
    private readonly Dictionary<string, string> published = new();
    private long lastRequest = DateTime.UtcNow.Ticks;
    private string cachedSelection;
    private DateTime refreshedDate;
    private DateTime refreshAfter;
    private ScheduleDay[] schedule;

    internal WidgetProvider()
    {
        timer = new Timer(delegate { _ = Publish(null); }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public void CreateWidget(WidgetContext context) { Request(context.Id); }

    public void Activate(WidgetContext context)
    {
        active.TryAdd(context.Id, 0);
        Request(context.Id);
    }

    public void Deactivate(string widgetId) { active.TryRemove(widgetId, out _); Touch(); }
    public void DeleteWidget(string widgetId, string customState) { Deactivate(widgetId); }
    public void OnActionInvoked(WidgetActionInvokedArgs args) { Request(args.WidgetContext.Id); }
    public void OnWidgetContextChanged(WidgetContextChangedArgs args) { Request(args.WidgetContext.Id); }

    private void Touch() { Interlocked.Exchange(ref lastRequest, DateTime.UtcNow.Ticks); }

    private void Request(string widgetId)
    {
        Touch();
        _ = Publish(widgetId);
    }

    internal bool IsIdle => active.IsEmpty &&
        DateTime.UtcNow.Ticks - Interlocked.Read(ref lastRequest) > TimeSpan.FromMinutes(2).Ticks;

    private async Task Publish(string widgetId)
    {
        var ids = widgetId == null ? active.Keys.ToArray() : new[] { widgetId };
        if (ids.Length == 0) return;
        await update.WaitAsync().ConfigureAwait(false);
        try
        {
            var selection = Schedule.ReadSelection();
            var utc = DateTime.UtcNow;
            var now = Schedule.Kyiv(utc);
            if (cachedSelection != selection.Key || utc >= refreshAfter || now.Date != refreshedDate)
            {
                schedule = await Schedule.Refresh(selection, cachedSelection == selection.Key ? schedule : null).ConfigureAwait(false);
                cachedSelection = selection.Key;
                refreshedDate = now.Date;
                refreshAfter = utc.AddMinutes(5);
                now = Schedule.Kyiv(DateTimeOffset.UtcNow);
            }
            var data = Card.Data(selection, Schedule.Find(schedule, now, 0), Schedule.Find(schedule, now, 1), now);
            var manager = WidgetManager.GetDefault();
            foreach (var id in ids)
            {
                if (widgetId == null && !active.ContainsKey(id)) continue;
                if (published.TryGetValue(id, out var previous) && previous == data) continue;
                manager.UpdateWidget(new WidgetUpdateRequestOptions(id) { Template = Card.Template, Data = data });
                published[id] = data;
            }
        }
        catch (Exception error) { Trace.TraceError(error.ToString()); }
        finally { update.Release(); }
    }

    public void Dispose() { timer.Dispose(); }
}
