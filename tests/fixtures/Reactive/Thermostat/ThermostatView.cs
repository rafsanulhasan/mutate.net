using ReactiveUI;

namespace Thermostat;

/// <summary>A view without a screen: the slider is a property.</summary>
public sealed class ThermostatView : ReactiveObject, IViewFor<ThermostatViewModel>
{
    private ThermostatViewModel? _viewModel;
    private int _slider;

    public ThermostatView(ThermostatViewModel viewModel)
    {
        ViewModel = viewModel;
        this.Bind(ViewModel, vm => vm.Target, v => v.Slider);
    }

    public int Slider
    {
        get => _slider;
        set => this.RaiseAndSetIfChanged(ref _slider, value);
    }

    public ThermostatViewModel? ViewModel
    {
        get => _viewModel;
        set => this.RaiseAndSetIfChanged(ref _viewModel, value);
    }

    object? IViewFor.ViewModel
    {
        get => ViewModel;
        set => ViewModel = (ThermostatViewModel?)value;
    }
}
