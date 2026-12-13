using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class NotePage : LoadingPage
{
    public NotePage(NoteViewModel viewModel) : base(viewModel) => InitializeComponent();
}
