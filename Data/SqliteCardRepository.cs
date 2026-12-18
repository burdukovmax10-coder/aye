using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using CreditCardsApp.Models;
using Microsoft.Data.Sqlite;

namespace CreditCardsApp.Data
{
    /// <summary>
    /// Реализация доступа к данным через встроенную СУБД SQLite.
    /// База создаётся автоматически в каталоге LocalAppData пользователя.
    /// Денежные значения сохраняются в целых копейках, чтобы избежать ошибок округления.
    /// </summary>
    public sealed class SqliteCardRepository : ICardRepository
    {
        private readonly string _connectionString;

        public string DatabasePath { get; }

        public SqliteCardRepository()
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CreditCardsAppLocal");

            Directory.CreateDirectory(folder);
            DatabasePath = Path.Combine(folder, "creditcards.db");

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared,
                ForeignKeys = true
            };

            _connectionString = builder.ToString();
        }

        private SqliteConnection OpenConnection()
        {
            var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA foreign_keys = ON;";
            command.ExecuteNonQuery();
            return connection;
        }

        public void Initialize()
        {
            using var connection = OpenConnection();

            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA journal_mode = WAL;";
                pragma.ExecuteNonQuery();
            }

            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"
CREATE TABLE IF NOT EXISTS Cards (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    CardNumber TEXT NOT NULL UNIQUE,
    BankName TEXT NOT NULL,
    HolderName TEXT NOT NULL,
    ExpiryDate TEXT NOT NULL,
    OpeningBalanceCents INTEGER NOT NULL,
    BalanceCents INTEGER NOT NULL,
    Status TEXT NOT NULL,
    CreatedAt TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS Operations (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    CardId INTEGER NOT NULL,
    OpType TEXT NOT NULL CHECK (OpType IN ('Пополнение', 'Списание')),
    AmountCents INTEGER NOT NULL CHECK (AmountCents > 0),
    Comment TEXT NOT NULL DEFAULT '',
    OpDate TEXT NOT NULL,
    FOREIGN KEY (CardId) REFERENCES Cards(Id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS IX_Operations_CardId ON Operations(CardId);
CREATE INDEX IF NOT EXISTS IX_Operations_OpDate ON Operations(OpDate);
";
                command.ExecuteNonQuery();
            }

            long count;
            using (var countCommand = connection.CreateCommand())
            {
                countCommand.CommandText = "SELECT COUNT(*) FROM Cards;";
                count = (long)countCommand.ExecuteScalar();
            }

            if (count == 0)
            {
                string legacyPath = Path.Combine(AppContext.BaseDirectory, "data.json");
                if (File.Exists(legacyPath))
                    ImportLegacyJson(connection, legacyPath);
                else
                    InsertDemoData(connection);
            }
        }

        public List<Card> GetCards(string search = "")
        {
            var result = new List<Card>();
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();

            if (string.IsNullOrWhiteSpace(search))
            {
                command.CommandText = @"
SELECT Id, CardNumber, BankName, HolderName, ExpiryDate,
       OpeningBalanceCents, BalanceCents, Status, CreatedAt
FROM Cards
ORDER BY Id DESC;";
            }
            else
            {
                command.CommandText = @"
SELECT Id, CardNumber, BankName, HolderName, ExpiryDate,
       OpeningBalanceCents, BalanceCents, Status, CreatedAt
FROM Cards
WHERE CardNumber LIKE $search OR BankName LIKE $search OR HolderName LIKE $search
ORDER BY Id DESC;";
                command.Parameters.AddWithValue("$search", "%" + search.Trim() + "%");
            }

            using var reader = command.ExecuteReader();
            while (reader.Read())
                result.Add(ReadCard(reader));

            return result;
        }

        public void InsertCard(Card card)
        {
            if (card == null)
                throw new ArgumentNullException(nameof(card));

            long openingCents = ToCents(card.OpeningBalance);
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"
INSERT INTO Cards
    (CardNumber, BankName, HolderName, ExpiryDate, OpeningBalanceCents,
     BalanceCents, Status, CreatedAt)
VALUES
    ($number, $bank, $holder, $expiry, $opening, $balance, $status, $created);";
            AddCardParameters(command, card, openingCents, openingCents);
            command.Parameters.AddWithValue("$created", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));

            try
            {
                command.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new InvalidOperationException("Карта с таким номером уже есть в списке.", ex);
            }
        }

        public void UpdateCard(Card card)
        {
            if (card == null)
                throw new ArgumentNullException(nameof(card));

            long openingCents = ToCents(card.OpeningBalance);
            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();

            long operationDelta = GetOperationDelta(connection, transaction, card.Id);
            long newBalance = checked(openingCents + operationDelta);
            if (newBalance < 0)
                throw new InvalidOperationException(
                    "Изменение начального баланса приведёт к отрицательному текущему балансу.");

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = @"
UPDATE Cards
SET CardNumber = $number,
    BankName = $bank,
    HolderName = $holder,
    ExpiryDate = $expiry,
    OpeningBalanceCents = $opening,
    BalanceCents = $balance,
    Status = $status
WHERE Id = $id;";
            AddCardParameters(command, card, openingCents, newBalance);
            command.Parameters.AddWithValue("$id", card.Id);

            try
            {
                int affected = command.ExecuteNonQuery();
                if (affected == 0)
                    throw new InvalidOperationException("Карта не найдена.");
                transaction.Commit();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new InvalidOperationException("Карта с таким номером уже есть в списке.", ex);
            }
        }

        public void DeleteCard(int id)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Cards WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
            // Связанные операции удаляются внешним ключом ON DELETE CASCADE.
        }

        public List<Operation> GetOperations()
        {
            var result = new List<Operation>();
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"
SELECT o.Id, o.CardId, o.OpType, o.AmountCents, o.Comment, o.OpDate,
       c.CardNumber, c.BankName
FROM Operations o
INNER JOIN Cards c ON c.Id = o.CardId
ORDER BY o.OpDate DESC, o.Id DESC;";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new Operation
                {
                    Id = reader.GetInt32(0),
                    CardId = reader.GetInt32(1),
                    OpType = reader.GetString(2),
                    Amount = FromCents(reader.GetInt64(3)),
                    Comment = reader.GetString(4),
                    OpDate = DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    CardDisplay = Card.Mask(reader.GetString(6)) + " · " + reader.GetString(7)
                });
            }

            return result;
        }

        public void AddOperation(int cardId, string opType, decimal amount, string comment)
        {
            ValidateOperation(opType, amount);
            long amountCents = ToCents(amount);

            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();

            Card card = GetCardById(connection, transaction, cardId);
            if (card == null)
                throw new InvalidOperationException("Карта не найдена.");
            if (card.Status != "Активна")
                throw new InvalidOperationException("Операция невозможна: карта не активна.");

            long delta = GetDelta(opType, amountCents);
            long newBalance = checked(ToCents(card.Balance) + delta);
            if (newBalance < 0)
                throw new InvalidOperationException(
                    "Недостаточно средств. Доступно: " + card.Balance.ToString("N2") + " ₽.");

            using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = @"
INSERT INTO Operations (CardId, OpType, AmountCents, Comment, OpDate)
VALUES ($cardId, $type, $amount, $comment, $date);";
                insert.Parameters.AddWithValue("$cardId", cardId);
                insert.Parameters.AddWithValue("$type", opType);
                insert.Parameters.AddWithValue("$amount", amountCents);
                insert.Parameters.AddWithValue("$comment", (comment ?? string.Empty).Trim());
                insert.Parameters.AddWithValue("$date", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
                insert.ExecuteNonQuery();
            }

            UpdateCurrentBalance(connection, transaction, cardId, newBalance);
            transaction.Commit();
        }

        public void UpdateOperation(Operation operation)
        {
            if (operation == null)
                throw new ArgumentNullException(nameof(operation));
            ValidateOperation(operation.OpType, operation.Amount);

            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();

            Operation existing = GetOperationById(connection, transaction, operation.Id);
            if (existing == null)
                throw new InvalidOperationException("Операция не найдена.");
            if (existing.CardId != operation.CardId)
                throw new InvalidOperationException("Для изменения операции нельзя менять привязанную карту.");

            Card card = GetCardById(connection, transaction, existing.CardId);
            long currentCents = ToCents(card.Balance);
            long oldDelta = GetDelta(existing.OpType, ToCents(existing.Amount));
            long newDelta = GetDelta(operation.OpType, ToCents(operation.Amount));
            long newBalance = checked(currentCents - oldDelta + newDelta);

            if (newBalance < 0)
                throw new InvalidOperationException("Изменение операции приведёт к отрицательному балансу карты.");

            using (var update = connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText = @"
UPDATE Operations
SET OpType = $type, AmountCents = $amount, Comment = $comment
WHERE Id = $id;";
                update.Parameters.AddWithValue("$type", operation.OpType);
                update.Parameters.AddWithValue("$amount", ToCents(operation.Amount));
                update.Parameters.AddWithValue("$comment", (operation.Comment ?? string.Empty).Trim());
                update.Parameters.AddWithValue("$id", operation.Id);
                update.ExecuteNonQuery();
            }

            UpdateCurrentBalance(connection, transaction, existing.CardId, newBalance);
            transaction.Commit();
        }

        public void DeleteOperation(int id)
        {
            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();

            Operation operation = GetOperationById(connection, transaction, id);
            if (operation == null)
                throw new InvalidOperationException("Операция не найдена.");

            Card card = GetCardById(connection, transaction, operation.CardId);
            long newBalance = checked(ToCents(card.Balance) - GetDelta(operation.OpType, ToCents(operation.Amount)));
            if (newBalance < 0)
                throw new InvalidOperationException(
                    "Нельзя удалить эту операцию: после пересчёта баланс карты станет отрицательным.");

            using (var delete = connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText = "DELETE FROM Operations WHERE Id = $id;";
                delete.Parameters.AddWithValue("$id", id);
                delete.ExecuteNonQuery();
            }

            UpdateCurrentBalance(connection, transaction, operation.CardId, newBalance);
            transaction.Commit();
        }

        private static void AddCardParameters(SqliteCommand command, Card card, long openingCents, long balanceCents)
        {
            command.Parameters.AddWithValue("$number", (card.CardNumber ?? string.Empty).Trim());
            command.Parameters.AddWithValue("$bank", (card.BankName ?? string.Empty).Trim());
            command.Parameters.AddWithValue("$holder", (card.HolderName ?? string.Empty).Trim());
            command.Parameters.AddWithValue("$expiry", (card.ExpiryDate ?? string.Empty).Trim());
            command.Parameters.AddWithValue("$opening", openingCents);
            command.Parameters.AddWithValue("$balance", balanceCents);
            command.Parameters.AddWithValue("$status", card.Status ?? "Активна");
        }

        private static Card ReadCard(SqliteDataReader reader)
        {
            return new Card
            {
                Id = reader.GetInt32(0),
                CardNumber = reader.GetString(1),
                BankName = reader.GetString(2),
                HolderName = reader.GetString(3),
                ExpiryDate = reader.GetString(4),
                OpeningBalance = FromCents(reader.GetInt64(5)),
                Balance = FromCents(reader.GetInt64(6)),
                Status = reader.GetString(7),
                CreatedAt = DateTime.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            };
        }

        private static Card GetCardById(SqliteConnection connection, SqliteTransaction transaction, int id)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = @"
SELECT Id, CardNumber, BankName, HolderName, ExpiryDate,
       OpeningBalanceCents, BalanceCents, Status, CreatedAt
FROM Cards WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            return reader.Read() ? ReadCard(reader) : null;
        }

        private static Operation GetOperationById(SqliteConnection connection, SqliteTransaction transaction, int id)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = @"
SELECT Id, CardId, OpType, AmountCents, Comment, OpDate
FROM Operations WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            if (!reader.Read())
                return null;

            return new Operation
            {
                Id = reader.GetInt32(0),
                CardId = reader.GetInt32(1),
                OpType = reader.GetString(2),
                Amount = FromCents(reader.GetInt64(3)),
                Comment = reader.GetString(4),
                OpDate = DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            };
        }

        private static long GetOperationDelta(SqliteConnection connection, SqliteTransaction transaction, int cardId)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = @"
SELECT COALESCE(SUM(CASE WHEN OpType = 'Пополнение' THEN AmountCents ELSE -AmountCents END), 0)
FROM Operations WHERE CardId = $cardId;";
            command.Parameters.AddWithValue("$cardId", cardId);
            return (long)command.ExecuteScalar();
        }

        private static void UpdateCurrentBalance(SqliteConnection connection, SqliteTransaction transaction, int cardId, long balanceCents)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE Cards SET BalanceCents = $balance WHERE Id = $id;";
            command.Parameters.AddWithValue("$balance", balanceCents);
            command.Parameters.AddWithValue("$id", cardId);
            command.ExecuteNonQuery();
        }

        private static long GetDelta(string opType, long amountCents)
        {
            return opType == "Пополнение" ? amountCents : -amountCents;
        }

        private static void ValidateOperation(string opType, decimal amount)
        {
            if (opType != "Пополнение" && opType != "Списание")
                throw new InvalidOperationException("Выберите корректный тип операции.");
            if (amount <= 0)
                throw new InvalidOperationException("Сумма операции должна быть больше нуля.");
            if (decimal.Round(amount, 2, MidpointRounding.AwayFromZero) != amount)
                throw new InvalidOperationException("Сумма операции должна содержать не более двух знаков после запятой.");
        }

        private static long ToCents(decimal amount)
        {
            return decimal.ToInt64(decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero));
        }

        private static decimal FromCents(long cents)
        {
            return cents / 100m;
        }

        private static void ImportLegacyJson(SqliteConnection connection, string filePath)
        {
            string json = File.ReadAllText(filePath);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            LegacyData legacy = JsonSerializer.Deserialize<LegacyData>(json, options) ?? new LegacyData();
            legacy.Cards ??= new List<LegacyCard>();
            legacy.Operations ??= new List<LegacyOperation>();

            using var transaction = connection.BeginTransaction();
            var cardOpeningBalances = new Dictionary<int, long>();

            foreach (LegacyCard card in legacy.Cards)
            {
                long current = ToCents(card.Balance);
                long delta = legacy.Operations
                    .Where(x => x.CardId == card.Id)
                    .Sum(x => GetDelta(x.OpType, ToCents(x.Amount)));
                long opening = current - delta;
                cardOpeningBalances[card.Id] = opening;

                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
INSERT INTO Cards
    (Id, CardNumber, BankName, HolderName, ExpiryDate, OpeningBalanceCents,
     BalanceCents, Status, CreatedAt)
VALUES
    ($id, $number, $bank, $holder, $expiry, $opening, $balance, $status, $created);";
                command.Parameters.AddWithValue("$id", card.Id);
                command.Parameters.AddWithValue("$number", card.CardNumber ?? string.Empty);
                command.Parameters.AddWithValue("$bank", card.BankName ?? string.Empty);
                command.Parameters.AddWithValue("$holder", card.HolderName ?? string.Empty);
                command.Parameters.AddWithValue("$expiry", card.ExpiryDate ?? string.Empty);
                command.Parameters.AddWithValue("$opening", opening);
                command.Parameters.AddWithValue("$balance", current);
                command.Parameters.AddWithValue("$status", card.Status ?? "Активна");
                command.Parameters.AddWithValue("$created", card.CreatedAt == default
                    ? DateTime.Now.ToString("O", CultureInfo.InvariantCulture)
                    : card.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }

            foreach (LegacyOperation operation in legacy.Operations)
            {
                if (!cardOpeningBalances.ContainsKey(operation.CardId))
                    continue;

                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
INSERT INTO Operations (Id, CardId, OpType, AmountCents, Comment, OpDate)
VALUES ($id, $cardId, $type, $amount, $comment, $date);";
                command.Parameters.AddWithValue("$id", operation.Id);
                command.Parameters.AddWithValue("$cardId", operation.CardId);
                command.Parameters.AddWithValue("$type", operation.OpType ?? "Пополнение");
                command.Parameters.AddWithValue("$amount", ToCents(operation.Amount));
                command.Parameters.AddWithValue("$comment", operation.Comment ?? string.Empty);
                command.Parameters.AddWithValue("$date", operation.OpDate == default
                    ? DateTime.Now.ToString("O", CultureInfo.InvariantCulture)
                    : operation.OpDate.ToString("O", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        private static void InsertDemoData(SqliteConnection connection)
        {
            var cards = new[]
            {
                new Card { CardNumber = "4276380012345678", BankName = "Сбербанк", HolderName = "Иванов Иван Иванович", ExpiryDate = "12/27", OpeningBalance = 125000m, Status = "Активна" },
                new Card { CardNumber = "5536913876543210", BankName = "Т-Банк", HolderName = "Иванов Иван Иванович", ExpiryDate = "09/26", OpeningBalance = 48250.50m, Status = "Активна" },
                new Card { CardNumber = "2200701055554444", BankName = "Альфа-Банк", HolderName = "Петрова Анна Сергеевна", ExpiryDate = "03/28", OpeningBalance = 0m, Status = "Заблокирована" },
                new Card { CardNumber = "5469120099998888", BankName = "ВТБ", HolderName = "Иванов Иван Иванович", ExpiryDate = "01/25", OpeningBalance = 15300m, Status = "Просрочена" }
            };

            using var transaction = connection.BeginTransaction();
            foreach (Card card in cards)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
INSERT INTO Cards
    (CardNumber, BankName, HolderName, ExpiryDate, OpeningBalanceCents,
     BalanceCents, Status, CreatedAt)
VALUES
    ($number, $bank, $holder, $expiry, $opening, $balance, $status, $created);";
                long cents = ToCents(card.OpeningBalance);
                command.Parameters.AddWithValue("$number", card.CardNumber);
                command.Parameters.AddWithValue("$bank", card.BankName);
                command.Parameters.AddWithValue("$holder", card.HolderName);
                command.Parameters.AddWithValue("$expiry", card.ExpiryDate);
                command.Parameters.AddWithValue("$opening", cents);
                command.Parameters.AddWithValue("$balance", cents);
                command.Parameters.AddWithValue("$status", card.Status);
                command.Parameters.AddWithValue("$created", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        public sealed class LegacyData
        {
            public List<LegacyCard> Cards { get; set; } = new List<LegacyCard>();
            public List<LegacyOperation> Operations { get; set; } = new List<LegacyOperation>();
        }

        public sealed class LegacyCard
        {
            public int Id { get; set; }
            public string CardNumber { get; set; }
            public string BankName { get; set; }
            public string HolderName { get; set; }
            public string ExpiryDate { get; set; }
            public decimal Balance { get; set; }
            public string Status { get; set; }
            public DateTime CreatedAt { get; set; }
        }

        public sealed class LegacyOperation
        {
            public int Id { get; set; }
            public int CardId { get; set; }
            public string OpType { get; set; }
            public decimal Amount { get; set; }
            public string Comment { get; set; }
            public DateTime OpDate { get; set; }
        }
    }
}
