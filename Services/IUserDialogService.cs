namespace CreditCardsApp.Services
{
    /// <summary>
    /// Абстракция сообщений и подтверждений. ViewModel не создаёт окна и не обращается к контролам.
    /// </summary>
    public interface IUserDialogService
    {
        bool Confirm(string message, string title);
        void ShowInfo(string message, string title);
        void ShowWarning(string message, string title);
        void ShowError(string message, string title);
    }
}
