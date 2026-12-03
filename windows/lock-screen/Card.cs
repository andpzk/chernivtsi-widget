using System.Globalization;
using System.Text.Json;

internal static class Card
{
    internal const string Template = """
        {
          "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
          "type": "AdaptiveCard",
          "version": "1.6",
          "header": null,
          "body": [
            { "type": "Image", "url": "${image}", "size": "Stretch", "altText": "${description}", "spacing": "None" }
          ]
        }
        """;

    internal static string Data(RegionSelection selection, ScheduleDay today, ScheduleDay tomorrow, DateTime now)
    {
        var cells = today != null && today.Date == now.Date && !today.Emergency ? today.Cells : Schedule.Unknown;
        var interval = Schedule.NextRange(today, tomorrow, now, out var state);
        var image = LockGraphic.Render(cells, now.TimeOfDay.TotalMinutes, interval, state);
        var time = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        var next = state switch
        {
            '-' => $"Наступний інтервал {interval}, відключення",
            '+' => $"Наступний інтервал {interval}, живлення",
            '~' => $"Наступний інтервал {interval}, можливе заживлення",
            _ => "Наступний інтервал невідомий"
        };
        return JsonSerializer.Serialize(new
        {
            image = "data:image/png;base64," + Convert.ToBase64String(image),
            description = $"{selection.Region.Name}, група {selection.Group}. {next}. Шкала з 00:00 до 24:00. Зараз {time} за Києвом."
        });
    }
}
