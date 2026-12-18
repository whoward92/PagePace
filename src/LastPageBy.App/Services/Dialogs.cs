namespace LastPageBy.App.Services;

public interface IDialogs
{
    Task AlertAsync(string title, string message);

    Task<bool> ConfirmAsync(string title, string message, string accept, string cancel = "Cancel");

    /// <summary>Returns the chosen option, or null if dismissed.</summary>
    Task<string?> ChooseAsync(string title, params string[] options);
}

public sealed class Dialogs : IDialogs
{
    private const string Cancel = "Cancel";

    private static Page Page => Shell.Current.CurrentPage;

    public Task AlertAsync(string title, string message) => Page.DisplayAlertAsync(title, message, "OK");

    public Task<bool> ConfirmAsync(string title, string message, string accept, string cancel = Cancel) =>
        Page.DisplayAlertAsync(title, message, accept, cancel);

    public async Task<string?> ChooseAsync(string title, params string[] options)
    {
        var choice = await Page.DisplayActionSheetAsync(title, Cancel, null, options);
        return options.Contains(choice) ? choice : null;
    }
}
