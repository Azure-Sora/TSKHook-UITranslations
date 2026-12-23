using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TSKHook.Workbench.Desktop;

public partial class LocalLabelsWindow : Window
{
    private readonly LocalLabelEditor editor;
    private readonly ObservableCollection<Pair> rows = [];
    private sealed class Pair
    {
        public string Source { get; set; } = "";
        public string Target { get; set; } = "";
    }

    public LocalLabelsWindow(string game)
    {
        editor = new LocalLabelEditor(game);
        InitializeComponent();
        Location.ToolTip = Location.Text = editor.FilePath;
        foreach (var item in editor.Labels.Entries)
            rows.Add(new Pair { Source = item.Key, Target = item.Value });
        Table.ItemsSource = rows;
        rows.CollectionChanged += (_, _) => RefreshCount();
        RefreshCount();
        Closing += OnClosing;
    }

    private void RefreshCount()
    {
        Hint.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DeleteButton.IsEnabled = Table.SelectedItems.Count != 0;
        Notify($"共 {rows.Count} 行。双击即可编辑，按 Ctrl + S 保存。");
    }

    private void Notify(string message, bool error = false)
    {
        Status.Foreground = new SolidColorBrush(error ? Color.FromRgb(175,43,62) : Color.FromRgb(56,79,119));
        Status.Text = message;
    }

    private void FinishTyping()
    {
        Table.CommitEdit(DataGridEditingUnit.Cell, true);
        Table.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeleteButton != null) DeleteButton.IsEnabled = Table.SelectedItems.Count != 0;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        FinishTyping();
        var item = new Pair();
        rows.Add(item);
        Table.SelectedItem = item;
        Table.CurrentCell = new DataGridCellInfo(item, Table.Columns[0]);
        Table.ScrollIntoView(item);
        Table.Focus();
        Table.BeginEdit();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        FinishTyping();
        foreach (var item in Table.SelectedItems.Cast<Pair>().ToArray()) rows.Remove(item);
    }

    private void Save_Executed(object sender, ExecutedRoutedEventArgs e) => Save();

    private bool Save()
    {
        try
        {
            FinishTyping();
            var count = editor.Save(rows.Select(p => (p.Source,p.Target)));
            foreach (var item in rows.Where(p => string.IsNullOrWhiteSpace(p.Source) && string.IsNullOrWhiteSpace(p.Target)).ToArray())
                rows.Remove(item);
            Notify($"已保存 {count} 条修词。若界面未更新，请按 F10 或重新进入该页面。");
            return true;
        }
        catch (Exception e) { Notify(e.Message, true); return false; }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        FinishTyping();
        var current = rows.Select(p => (p.Source.Trim(), p.Target.Trim())).Where(p => p != ("",""));
        if (current.SequenceEqual(editor.Labels.Entries.Select(p => (p.Key,p.Value)))) return;
        var choice = MessageBox.Show(this, "关闭前保存本地修词吗？", "有未保存的修改",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        e.Cancel = choice == MessageBoxResult.Cancel || (choice == MessageBoxResult.Yes && !Save());
    }
}
