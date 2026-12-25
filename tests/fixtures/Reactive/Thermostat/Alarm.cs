namespace Thermostat;

/// <summary>Rings when a room gets too cold.</summary>
public static class Alarm
{
    /// <summary>One message per time the room gets colder than <paramref name="limit"/>, at most three.</summary>
    public static IObservable<string> Messages(IObservable<int> temperatures, int limit) => temperatures
        .Select(degrees => degrees < limit)
        .DistinctUntilChanged()
        .Where(cold => cold)
        .Select(_ => "Too cold")
        .Take(3);

    /// <summary>Tells <paramref name="show"/> about every message, and about a sensor that stopped working.</summary>
    public static IDisposable Watch(IObservable<string> messages, Action<string> show) =>
        messages.StartWith("Watching").Subscribe(show, error => show("Broken: " + error.Message));
}
