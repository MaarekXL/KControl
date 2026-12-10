using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using PmnMinerApp.Infrastructure;
using PmnMinerApp.Services;
using PmnMinerApp.ViewModels;

namespace PmnMinerApp;

public partial class RewardsWindow : Window
{
    internal RewardsWindow(MainViewModel model)
    {
        InitializeComponent();
        WindowsAppearance.UseDarkCaption(this);
        Entries.ItemsSource = model.RewardEntries.Select(entry => new
        {
            LocalTime = entry.At.ToLocalTime().ToString("g", model.RewardsCulture),
            Description = model.RewardDescription(entry),
            Amount = model.FormatKrx(entry.Krx),
            Transaction = RewardService.TransactionLink(entry.TransactionId)
        }).ToArray();
    }

    private void OpenTransaction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Uri uri }) return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
