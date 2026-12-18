using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

/// <summary>
/// Base for every page: binds its view model, reloads it each time the page appears, and keeps any
/// running time on it moving while it is showing.
/// </summary>
public abstract class LoadingPage : ContentPage
{
    private IDispatcherTimer? _ticker;

    protected LoadingPage(ILoadable viewModel) => BindingContext = viewModel;

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (BindingContext is ITicking ticking)
        {
            if (_ticker is null)
            {
                _ticker = Dispatcher.CreateTimer();
                _ticker.Interval = TimeSpan.FromSeconds(1);
                _ticker.Tick += (_, _) => ticking.Tick();
            }

            _ticker.Start();
        }

        // Load handles its own failures, so nothing can escape this async void.
        await ((ILoadable)BindingContext).LoadAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _ticker?.Stop();
    }
}
