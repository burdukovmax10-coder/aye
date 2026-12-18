using System.Windows;

namespace CreditCardsApp.Services
{
    /// <summary>
    /// WPF-реализация сервиса диалоговых сообщений.
    /// Этот класс относится к UI-слою, а ViewModel работает только с интерфейсом IUserDialogService.
    /// </summary>
    public sealed class WpfDialogService : IUserDialogService
    {
        public bool Confirm(string message, string title)
        {
            return MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
                == MessageBoxResult.Yes;
        }

        public void ShowInfo(string message, string title)
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void ShowWarning(string message, string title)
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        public void ShowError(string message, string title)
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
