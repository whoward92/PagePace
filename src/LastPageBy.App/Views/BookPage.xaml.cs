using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class BookPage : LoadingPage
{
    public BookPage(BookViewModel viewModel) : base(viewModel) => InitializeComponent();
}
