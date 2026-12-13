using System.Windows;
using AuraTxt.Core.Services;
using AuraTxt.Resources;

namespace AuraTxt.Windows;

/// Asks for a snippet-tab name (new tab / rename). `validate` is SnippetStore.Validate,
/// so the rules (no \ / : * ? " &lt; &gt; |, no leading _ or ., unique) live in one place.
public partial class SnippetTabNameDialog : Window
{
    private readonly Func<string, SnippetStore.NameError> _validate;

    public string Result { get; private set; } = "";

    public SnippetTabNameDialog(string title, string initial, Func<string, SnippetStore.NameError> validate)
    {
        InitializeComponent();
        Title = title;
        _validate = validate;
        NameBox.Text = initial;
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private void OK_Click(object sender, RoutedEventArgs e)
    {
        var error = _validate(NameBox.Text);
        if (error != SnippetStore.NameError.None)
        {
            ErrorText.Text = error == SnippetStore.NameError.Exists ? Strings.Snippet_NameExists : Strings.Snippet_NameInvalid;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        Result = NameBox.Text;
        DialogResult = true;
    }
}
