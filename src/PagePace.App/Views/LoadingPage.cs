using PagePace.App.ViewModels;

namespace PagePace.App.Views;

/// <summary>Base for every page: binds its view model and reloads it each time the page appears.</summary>
public abstract class LoadingPage : ContentPage
{
    protected LoadingPage(ILoadable viewModel) => BindingContext = viewModel;

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Load handles its own failures, so nothing can escape this async void.
        await ((ILoadable)BindingContext).LoadAsync();
    }
}
