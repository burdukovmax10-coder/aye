using System;

namespace CreditCardsApp.Models
{
    /// <summary>
    /// Операция пополнения или списания по карте.
    /// </summary>
    public class Operation
    {
        public int Id { get; set; }
        public int CardId { get; set; }
        public string CardDisplay { get; set; } = string.Empty;
        public string OpType { get; set; } = "Пополнение";
        public decimal Amount { get; set; }
        public string Comment { get; set; } = string.Empty;
        public DateTime OpDate { get; set; }

        public string AmountText
        {
            get
            {
                string sign = OpType == "Пополнение" ? "+" : "-";
                return sign + Amount.ToString("N2") + " ₽";
            }
        }
    }
}
