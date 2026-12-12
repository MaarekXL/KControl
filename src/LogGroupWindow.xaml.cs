using System.Windows;
using PmnMinerApp.Infrastructure;

namespace PmnMinerApp;

public partial class LogGroupWindow : Window
{
    internal LogGroupWindow(string text)
    {
        InitializeComponent();
        WindowsAppearance.UseDarkCaption(this);
        Messages.Text = text;
    }
}
