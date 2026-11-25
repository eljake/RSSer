using System.Configuration;
using System.Data;
using System.Windows;

namespace RSSer
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : System.Windows.Application
    {
        public App()
        {
#pragma warning disable WPF0001, WFO5001 // ThemeMode and SetColorMode are marked experimental.
            // Follow the Windows light/dark setting, including live changes.
            ThemeMode = ThemeMode.System;
            System.Windows.Forms.Application.SetColorMode(System.Windows.Forms.SystemColorMode.System);
#pragma warning restore WPF0001, WFO5001
        }
    }

}
