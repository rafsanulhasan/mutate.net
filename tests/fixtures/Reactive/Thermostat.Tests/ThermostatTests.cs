using ReactiveUI.Builder;

namespace Thermostat.Tests;

public sealed class ThermostatTests
{
    private readonly Source<int> _temperatures = new();

    static ThermostatTests() => RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp();

    [Fact]
    public void Heats_while_the_room_is_colder_than_the_target()
    {
        var thermostat = new ThermostatViewModel(_temperatures);
        _temperatures.Send(18);
        Assert.True(thermostat.IsHeating);
        _temperatures.Send(21);
        Assert.False(thermostat.IsHeating);
        thermostat.Target = 25;
        Assert.True(thermostat.IsHeating);
    }

    [Fact]
    public void A_broken_sensor_changes_nothing()
    {
        var thermostat = new ThermostatViewModel(_temperatures);
        _temperatures.Send(21);
        _temperatures.Send(-100);
        Assert.False(thermostat.IsHeating);
    }

    [Fact]
    public void Tells_about_a_new_target()
    {
        var thermostat = new ThermostatViewModel(_temperatures);
        List<string?> changed = [];
        thermostat.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        thermostat.Target = 25;
        Assert.Equal(["Target"], changed);
    }

    [Fact]
    public void Reset_works_only_when_there_is_something_to_reset()
    {
        var thermostat = new ThermostatViewModel(_temperatures);
        Assert.False(thermostat.Reset.CanExecute(null));
        thermostat.Target = 25;
        Assert.True(thermostat.Reset.CanExecute(null));
        thermostat.Reset.Execute(null);
        Assert.Equal(20, thermostat.Target);
    }

    [Fact]
    public void Boost_tells_once()
    {
        var thermostat = new ThermostatViewModel(_temperatures);
        int changes = 0;
        thermostat.PropertyChanged += (_, e) => changes += e.PropertyName == "Target" ? 1 : 0;
        thermostat.Boost();
        Assert.Equal((30, 1), (thermostat.Target, changes));
    }

    [Fact]
    public void The_slider_and_the_target_follow_each_other()
    {
        var thermostat = new ThermostatViewModel(_temperatures);
        var view = new ThermostatView(thermostat);
        Assert.Equal(20, view.Slider);
        view.Slider = 23;
        Assert.Equal(23, thermostat.Target);
        thermostat.Target = 19;
        Assert.Equal(19, view.Slider);
    }

    [Fact]
    public void Rings_once_each_time_it_gets_cold_and_at_most_three_times()
    {
        List<string> rung = [];
        using IDisposable _ = Alarm.Watch(Alarm.Messages(_temperatures, 10), rung.Add);
        Send(5, 4, 15);
        Assert.Equal(["Watching", "Too cold"], rung);
        Send(5, 15, 5, 15, 5);
        Assert.Equal(["Watching", "Too cold", "Too cold", "Too cold"], rung);

        void Send(params int[] degrees) => Array.ForEach(degrees, _temperatures.Send);
    }

    [Fact]
    public void Says_that_the_sensor_is_broken()
    {
        List<string> shown = [];
        using IDisposable _ = Alarm.Watch(Alarm.Messages(_temperatures, 10), shown.Add);
        _temperatures.Fail(new InvalidOperationException("no power"));
        Assert.Equal(["Watching", "Broken: no power"], shown);
    }

    /// <summary>A stream the test sends values through; neither library's subject, so that the tests are the same for both.</summary>
    private sealed class Source<T> : IObservable<T>
    {
        private readonly List<IObserver<T>> _observers = [];

        public IDisposable Subscribe(IObserver<T> observer)
        {
            _observers.Add(observer);
            return new Subscription(() => _observers.Remove(observer));
        }

        public void Send(T value) => _observers.ToList().ForEach(o => o.OnNext(value));

        public void Fail(Exception error) => _observers.ToList().ForEach(o => o.OnError(error));

        private sealed class Subscription(Action end) : IDisposable
        {
            public void Dispose() => end();
        }
    }
}
