using System.Collections.Generic;
using CreditCardsApp.Models;

namespace CreditCardsApp.Data
{
    /// <summary>
    /// Контракт для доступа к картам и операциям.
    /// ViewModel зависит от интерфейса, а не от конкретной СУБД.
    /// </summary>
    public interface ICardRepository
    {
        string DatabasePath { get; }
        void Initialize();

        List<Card> GetCards(string search = "");
        void InsertCard(Card card);
        void UpdateCard(Card card);
        void DeleteCard(int id);

        List<Operation> GetOperations();
        void AddOperation(int cardId, string opType, decimal amount, string comment);
        void UpdateOperation(Operation operation);
        void DeleteOperation(int id);
    }
}
