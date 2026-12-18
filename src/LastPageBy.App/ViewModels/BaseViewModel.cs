using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core;

namespace LastPageBy.App.ViewModels;

public abstract partial class BaseViewModel(IDialogs dialogs, ILogger logger) : ObservableObject
{
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    protected IDialogs Dialogs => dialogs;

    protected ILogger Logger => logger;

    /// <summary>
    /// Runs one action at a time and turns failures into a message. Broken rules explain themselves;
    /// anything else is a fault, so it is logged and described honestly.
    /// </summary>
    protected async Task RunAsync(Func<Task> action)
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            await action();
        }
        catch (TrackerException ex)
        {
            await dialogs.AlertAsync("Can't do that", ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected failure in {ViewModel}", GetType().Name);
            await dialogs.AlertAsync("Something went wrong", $"Last Page By hit an unexpected problem. ({ex.Message})");
        }
        finally
        {
            IsBusy = false;
        }
    }
}

/// <summary>A screen that reloads each time it appears.</summary>
public interface ILoadable
{
    Task LoadAsync();
}

/// <summary>A screen showing running time. Called once a second while visible.</summary>
public interface ITicking
{
    void Tick();
}
