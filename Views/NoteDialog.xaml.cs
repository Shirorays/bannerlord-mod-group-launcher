using System.Windows;

namespace BannerlordGroupLauncher.Views;

/// <summary>模组备注编辑弹窗；确定返回写入的备注，取消放弃。</summary>
public partial class NoteDialog : Window
{
    public NoteDialog(string initialNote)
    {
        InitializeComponent();
        NoteBox.Text = initialNote ?? string.Empty;
        NoteBox.Focus();
    }

    /// <summary>弹窗内填写的备注文本。</summary>
    public string Note => NoteBox.Text;

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
