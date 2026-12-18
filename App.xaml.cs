using System;
using System.Windows;
using CreditCardsApp.Data;
using CreditCardsApp.Services;
using CreditCardsApp.ViewModels;

namespace CreditCardsApp
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try
            {
                var repository = new SqliteCardRepository();
                repository.Initialize();

                var dialogService = new WpfDialogService();
                var viewModel = new MainViewModel(repository, dialogService);
                var window = new MainWindow
                {
                    DataContext = viewModel
                };

                MainWindow = window;
                window.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Не удалось запустить приложение или открыть локальную базу SQLite.\n\n" + ex.Message,
                    "Ошибка запуска",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                Shutdown(-1);
            }
        }
    }
}
