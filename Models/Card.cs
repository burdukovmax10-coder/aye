using System;
using System.Linq;

namespace CreditCardsApp.Models
{
    /// <summary>
    /// Модель кредитной карты.
    /// </summary>
    public class Card
    {
        public int Id { get; set; }
        public string CardNumber { get; set; } = string.Empty;
        public string BankName { get; set; } = string.Empty;
        public string HolderName { get; set; } = string.Empty;
        public string ExpiryDate { get; set; } = string.Empty;
        public decimal OpeningBalance { get; set; }
        public decimal Balance { get; set; }
        public string Status { get; set; } = "Активна";
        public DateTime CreatedAt { get; set; }

        public string MaskedNumber => Mask(CardNumber);
        public string DisplayName => Mask(CardNumber) + " · " + BankName;

        public static string Mask(string number)
        {
            if (string.IsNullOrWhiteSpace(number))
                return string.Empty;

            string digits = new string(number.Where(char.IsDigit).ToArray());
            if (digits.Length < 4)
                return number;

            return "**** **** **** " + digits.Substring(digits.Length - 4);
        }
    }
}
