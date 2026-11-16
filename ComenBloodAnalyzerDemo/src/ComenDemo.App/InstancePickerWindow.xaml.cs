using System.Windows;
using System.Windows.Controls;
using MessageBox = System.Windows.MessageBox;
using TextBox = System.Windows.Controls.TextBox;

namespace ComenDemo.App;

public partial class InstancePickerWindow : Window
{
    public string? SelectedInstanceName { get; private set; }

    public InstancePickerWindow(IEnumerable<string> existingNames, string suggestedName)
    {
        InitializeComponent();

        InstanceCombo.ItemsSource = existingNames?.ToList() ?? new List<string>();
        InstanceCombo.Text = suggestedName;

        Loaded += (_, _) =>
        {
            InstanceCombo.Focus();
            if (InstanceCombo.Template?.FindName("PART_EditableTextBox", InstanceCombo) is TextBox textBox)
            {
                textBox.Focus();
                textBox.SelectAll();
            }
        };
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
        var name = InstanceCombo.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            MessageBox.Show("请输入实例名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SelectedInstanceName = name;
        DialogResult = true;
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
