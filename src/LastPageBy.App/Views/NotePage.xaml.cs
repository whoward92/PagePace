using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class NotePage : LoadingPage
{
    public NotePage(NoteViewModel viewModel) : base(viewModel) => InitializeComponent();
}
