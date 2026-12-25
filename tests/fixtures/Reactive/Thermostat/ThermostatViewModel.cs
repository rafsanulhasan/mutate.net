using System.Windows.Input;
using ReactiveUI;

namespace Thermostat;

/// <summary>Heats while the room is colder than the target.</summary>
public sealed class ThermostatViewModel : ReactiveObject
{
    private readonly ObservableAsPropertyHelper<bool> _isHeating;
    private int _target = 20;

    public ThermostatViewModel(IObservable<int> temperatures)
    {
        _isHeating = temperatures
            .Where(degrees => degrees > -50) // a broken sensor sends -100
            .CombineLatest(this.WhenAnyValue(x => x.Target), (degrees, target) => degrees < target)
            .ToProperty(this, x => x.IsHeating);
        Reset = ReactiveCommand.Create(() => { Target = 20; }, this.WhenAnyValue(x => x.Target, target => target != 20));
    }

    public int Target
    {
        get => _target;
        set => this.RaiseAndSetIfChanged(ref _target, value);
    }

    public bool IsHeating => _isHeating.Value;

    public ICommand Reset { get; }

    /// <summary>Changes the target twice and tells about it once.</summary>
    public void Boost()
    {
        using (DelayChangeNotifications())
        {
            Target += 5;
            Target += 5;
        }
    }
}
