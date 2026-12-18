using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CreditCardsApp.Commands;
using CreditCardsApp.Data;
using CreditCardsApp.Models;
using CreditCardsApp.Services;

namespace CreditCardsApp.ViewModels
{
    /// <summary>
    /// ViewModel главного окна. Содержит состояние интерфейса, проверку ввода и команды.
    /// Не знает о Window, TextBox, DataGrid, ComboBox и других элементах View.
    /// </summary>
    public sealed class MainViewModel : ViewModelBase
    {
        private readonly ICardRepository _repository;
        private readonly IUserDialogService _dialogs;
        private int? _editingCardId;

        private string _searchText = string.Empty;
        private Card _selectedCard;
        private Card _selectedCardForOperation;
        private Operation _selectedOperation;
        private string _cardNumber = string.Empty;
        private string _bankName = string.Empty;
        private string _holderName = string.Empty;
        private string _expiryDate = string.Empty;
        private string _openingBalanceText = "0";
        private string _selectedStatus = "Активна";
        private string _selectedOperationType = "Пополнение";
        private string _operationAmountText = string.Empty;
        private string _operationComment = string.Empty;
        private string _connectionStatus = "SQLite подключена";

        public ObservableCollection<Card> Cards { get; } = new ObservableCollection<Card>();
        public ObservableCollection<Card> CardOptions { get; } = new ObservableCollection<Card>();
        public ObservableCollection<Operation> Operations { get; } = new ObservableCollection<Operation>();
        public ObservableCollection<string> CardStatuses { get; } = new ObservableCollection<string>
        {
            "Активна", "Заблокирована", "Просрочена"
        };
        public ObservableCollection<string> OperationTypes { get; } = new ObservableCollection<string>
        {
            "Пополнение", "Списание"
        };

        public RelayCommand SaveCardCommand { get; }
        public RelayCommand ClearCardFormCommand { get; }
        public RelayCommand DeleteCardCommand { get; }
        public RelayCommand RefreshCommand { get; }
        public RelayCommand SaveOperationCommand { get; }
        public RelayCommand ClearOperationFormCommand { get; }
        public RelayCommand DeleteOperationCommand { get; }

        public MainViewModel(ICardRepository repository, IUserDialogService dialogs)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

            SaveCardCommand = new RelayCommand(SaveCard);
            ClearCardFormCommand = new RelayCommand(ClearCardForm);
            DeleteCardCommand = new RelayCommand(DeleteCard, () => SelectedCard != null);
            RefreshCommand = new RelayCommand(RefreshData);
            SaveOperationCommand = new RelayCommand(SaveOperation, () => SelectedCardForOperation != null);
            ClearOperationFormCommand = new RelayCommand(ClearOperationForm);
            DeleteOperationCommand = new RelayCommand(DeleteOperation, () => SelectedOperation != null);

            RefreshData();
        }

        public string DatabasePath => _repository.DatabasePath;

        public string ConnectionStatus
        {
            get => _connectionStatus;
            private set => SetProperty(ref _connectionStatus, value);
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value ?? string.Empty))
                    LoadCards();
            }
        }

        public Card SelectedCard
        {
            get => _selectedCard;
            set
            {
                if (SetProperty(ref _selectedCard, value))
                {
                    if (value != null)
                    {
                        FillCardForm(value);
                    }
                    else if (_editingCardId.HasValue)
                    {
                        _editingCardId = null;
                        CardNumber = string.Empty;
                        BankName = string.Empty;
                        HolderName = string.Empty;
                        ExpiryDate = string.Empty;
                        OpeningBalanceText = "0";
                        SelectedStatus = "Активна";
                        OnPropertyChanged(nameof(CardFormTitle));
                        OnPropertyChanged(nameof(SaveCardButtonText));
                    }

                    DeleteCardCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public Card SelectedCardForOperation
        {
            get => _selectedCardForOperation;
            set
            {
                if (SetProperty(ref _selectedCardForOperation, value))
                    SaveOperationCommand.RaiseCanExecuteChanged();
            }
        }

        public Operation SelectedOperation
        {
            get => _selectedOperation;
            set
            {
                if (SetProperty(ref _selectedOperation, value))
                {
                    if (value != null)
                    {
                        SelectedOperationType = value.OpType;
                        OperationAmountText = value.Amount.ToString("0.00", CultureInfo.InvariantCulture);
                        OperationComment = value.Comment;
                        SelectedCardForOperation = CardOptions.FirstOrDefault(c => c.Id == value.CardId);
                    }
                    else
                    {
                        SelectedOperationType = "Пополнение";
                        OperationAmountText = string.Empty;
                        OperationComment = string.Empty;
                    }

                    OnPropertyChanged(nameof(OperationFormTitle));
                    OnPropertyChanged(nameof(IsOperationCardSelectionEnabled));
                    OnPropertyChanged(nameof(SaveOperationButtonText));
                    DeleteOperationCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public string CardNumber
        {
            get => _cardNumber;
            set => SetProperty(ref _cardNumber, value ?? string.Empty);
        }

        public string BankName
        {
            get => _bankName;
            set => SetProperty(ref _bankName, value ?? string.Empty);
        }

        public string HolderName
        {
            get => _holderName;
            set => SetProperty(ref _holderName, value ?? string.Empty);
        }

        public string ExpiryDate
        {
            get => _expiryDate;
            set => SetProperty(ref _expiryDate, value ?? string.Empty);
        }

        public string OpeningBalanceText
        {
            get => _openingBalanceText;
            set => SetProperty(ref _openingBalanceText, value ?? string.Empty);
        }

        public string SelectedStatus
        {
            get => _selectedStatus;
            set => SetProperty(ref _selectedStatus, value ?? "Активна");
        }

        public string SelectedOperationType
        {
            get => _selectedOperationType;
            set => SetProperty(ref _selectedOperationType, value ?? "Пополнение");
        }

        public string OperationAmountText
        {
            get => _operationAmountText;
            set => SetProperty(ref _operationAmountText, value ?? string.Empty);
        }

        public string OperationComment
        {
            get => _operationComment;
            set => SetProperty(ref _operationComment, value ?? string.Empty);
        }

        public string CardFormTitle => _editingCardId.HasValue ? "Редактирование карты" : "Новая карта";
        public string SaveCardButtonText => _editingCardId.HasValue ? "Сохранить изменения" : "Добавить карту";
        public string OperationFormTitle => SelectedOperation == null ? "Новая операция" : "Редактирование операции";
        public bool IsOperationCardSelectionEnabled => SelectedOperation == null;
        public string SaveOperationButtonText => SelectedOperation == null ? "Провести операцию" : "Сохранить операцию";
        public string CardsCountText => "Всего карт: " + Cards.Count;
        public string OperationsCountText => "Операций: " + Operations.Count;

        private void RefreshData()
        {
            int? selectedOperationCardId = SelectedCardForOperation?.Id;
            LoadCards();
            LoadCardOptions(selectedOperationCardId);
            LoadOperations();
            ConnectionStatus = "SQLite подключена";
            OnPropertyChanged(nameof(CardsCountText));
            OnPropertyChanged(nameof(OperationsCountText));
        }

        private void LoadCards()
        {
            try
            {
                Cards.Clear();
                foreach (Card card in _repository.GetCards(SearchText))
                    Cards.Add(card);

                OnPropertyChanged(nameof(CardsCountText));
            }
            catch (Exception ex)
            {
                ConnectionStatus = "Ошибка чтения данных";
                _dialogs.ShowError("Не удалось загрузить список карт.\n\n" + ex.Message, "Ошибка базы данных");
            }
        }

        private void LoadCardOptions(int? selectedId = null)
        {
            CardOptions.Clear();
            foreach (Card card in _repository.GetCards())
                CardOptions.Add(card);

            if (selectedId.HasValue)
            {
                SelectedCardForOperation = CardOptions.FirstOrDefault(c => c.Id == selectedId.Value)
                    ?? CardOptions.FirstOrDefault();
            }
            else if (SelectedCardForOperation == null && CardOptions.Count > 0)
            {
                SelectedCardForOperation = CardOptions[0];
            }

            OnPropertyChanged(nameof(CardsCountText));
        }

        private void LoadOperations()
        {
            int? selectedId = SelectedOperation?.Id;
            Operations.Clear();
            foreach (Operation operation in _repository.GetOperations())
                Operations.Add(operation);

            if (selectedId.HasValue)
                SelectedOperation = Operations.FirstOrDefault(x => x.Id == selectedId.Value);

            OnPropertyChanged(nameof(OperationsCountText));
        }

        private void SaveCard()
        {
            string number = new string((CardNumber ?? string.Empty).Where(char.IsDigit).ToArray());
            string bank = BankName.Trim();
            string holder = HolderName.Trim();
            string expiry = ExpiryDate.Trim();

            if (number.Length != 16)
            {
                _dialogs.ShowWarning("Номер карты должен содержать ровно 16 цифр.", "Проверка данных");
                return;
            }
            if (bank.Length == 0)
            {
                _dialogs.ShowWarning("Укажите банк.", "Проверка данных");
                return;
            }
            if (holder.Length == 0)
            {
                _dialogs.ShowWarning("Укажите владельца карты.", "Проверка данных");
                return;
            }
            if (!Regex.IsMatch(expiry, @"^(0[1-9]|1[0-2])/\d{2}$"))
            {
                _dialogs.ShowWarning("Срок действия укажите в формате ММ/ГГ, например 12/27.", "Проверка данных");
                return;
            }
            if (!TryParseMoney(OpeningBalanceText, out decimal openingBalance) || openingBalance < 0)
            {
                _dialogs.ShowWarning("Начальный баланс должен быть неотрицательным числом.", "Проверка данных");
                return;
            }

            var card = new Card
            {
                Id = _editingCardId ?? 0,
                CardNumber = number,
                BankName = bank,
                HolderName = holder,
                ExpiryDate = expiry,
                OpeningBalance = openingBalance,
                Status = SelectedStatus
            };

            try
            {
                if (_editingCardId.HasValue)
                    _repository.UpdateCard(card);
                else
                    _repository.InsertCard(card);

                _dialogs.ShowInfo("Данные карты сохранены.", "Готово");
                ClearCardForm();
                RefreshData();
            }
            catch (InvalidOperationException ex)
            {
                _dialogs.ShowWarning(ex.Message, "Проверка данных");
            }
            catch (Exception ex)
            {
                _dialogs.ShowError("Не удалось сохранить карту.\n\n" + ex.Message, "Ошибка");
            }
        }

        private void FillCardForm(Card card)
        {
            _editingCardId = card.Id;
            CardNumber = FormatCardNumber(card.CardNumber);
            BankName = card.BankName;
            HolderName = card.HolderName;
            ExpiryDate = card.ExpiryDate;
            OpeningBalanceText = card.OpeningBalance.ToString("0.00", CultureInfo.InvariantCulture);
            SelectedStatus = card.Status;
            OnPropertyChanged(nameof(CardFormTitle));
            OnPropertyChanged(nameof(SaveCardButtonText));
        }

        private void ClearCardForm()
        {
            _editingCardId = null;
            CardNumber = string.Empty;
            BankName = string.Empty;
            HolderName = string.Empty;
            ExpiryDate = string.Empty;
            OpeningBalanceText = "0";
            SelectedStatus = "Активна";
            SelectedCard = null;
            OnPropertyChanged(nameof(CardFormTitle));
            OnPropertyChanged(nameof(SaveCardButtonText));
            DeleteCardCommand.RaiseCanExecuteChanged();
        }

        private void DeleteCard()
        {
            if (SelectedCard == null)
                return;

            bool confirmed = _dialogs.Confirm(
                "Удалить карту? История операций по этой карте также будет удалена.",
                "Подтверждение удаления");
            if (!confirmed)
                return;

            try
            {
                _repository.DeleteCard(SelectedCard.Id);
                ClearCardForm();
                RefreshData();
            }
            catch (Exception ex)
            {
                _dialogs.ShowError("Не удалось удалить карту.\n\n" + ex.Message, "Ошибка");
            }
        }

        private void SaveOperation()
        {
            if (SelectedCardForOperation == null)
            {
                _dialogs.ShowWarning("Выберите карту.", "Проверка данных");
                return;
            }
            if (!TryParseMoney(OperationAmountText, out decimal amount) || amount <= 0)
            {
                _dialogs.ShowWarning("Введите сумму больше нуля, например 1500 или 1500,50.", "Проверка данных");
                return;
            }

            try
            {
                if (SelectedOperation == null)
                {
                    _repository.AddOperation(
                        SelectedCardForOperation.Id,
                        SelectedOperationType,
                        amount,
                        OperationComment);
                    _dialogs.ShowInfo("Операция проведена, баланс карты обновлён.", "Готово");
                }
                else
                {
                    _repository.UpdateOperation(new Operation
                    {
                        Id = SelectedOperation.Id,
                        CardId = SelectedOperation.CardId,
                        OpType = SelectedOperationType,
                        Amount = amount,
                        Comment = OperationComment
                    });
                    _dialogs.ShowInfo("Операция изменена, баланс карты пересчитан.", "Готово");
                }

                ClearOperationForm();
                RefreshData();
            }
            catch (InvalidOperationException ex)
            {
                _dialogs.ShowWarning(ex.Message, "Проверка операции");
            }
            catch (Exception ex)
            {
                _dialogs.ShowError("Не удалось сохранить операцию.\n\n" + ex.Message, "Ошибка");
            }
        }

        private void DeleteOperation()
        {
            if (SelectedOperation == null)
                return;

            bool confirmed = _dialogs.Confirm(
                "Удалить выбранную операцию? Баланс карты будет пересчитан.",
                "Подтверждение удаления");
            if (!confirmed)
                return;

            try
            {
                _repository.DeleteOperation(SelectedOperation.Id);
                ClearOperationForm();
                RefreshData();
            }
            catch (InvalidOperationException ex)
            {
                _dialogs.ShowWarning(ex.Message, "Удаление операции");
            }
            catch (Exception ex)
            {
                _dialogs.ShowError("Не удалось удалить операцию.\n\n" + ex.Message, "Ошибка");
            }
        }

        private void ClearOperationForm()
        {
            SelectedOperation = null;
            SelectedOperationType = "Пополнение";
            OperationAmountText = string.Empty;
            OperationComment = string.Empty;
            if (CardOptions.Count > 0 && SelectedCardForOperation == null)
                SelectedCardForOperation = CardOptions[0];
            OnPropertyChanged(nameof(OperationFormTitle));
            OnPropertyChanged(nameof(IsOperationCardSelectionEnabled));
            OnPropertyChanged(nameof(SaveOperationButtonText));
        }

        private static bool TryParseMoney(string text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string normalized = text
                .Replace(" ", string.Empty)
                .Replace("\u00A0", string.Empty)
                .Replace("\u202F", string.Empty)
                .Replace("₽", string.Empty)
                .Replace(',', '.');

            if (!decimal.TryParse(
                normalized,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out value))
            {
                return false;
            }

            return decimal.Round(value, 2, MidpointRounding.AwayFromZero) == value;
        }

        private static string FormatCardNumber(string number)
        {
            if (string.IsNullOrWhiteSpace(number))
                return string.Empty;

            string digits = new string(number.Where(char.IsDigit).ToArray());
            return string.Join(" ", Enumerable.Range(0, (digits.Length + 3) / 4)
                .Select(i => digits.Substring(i * 4, Math.Min(4, digits.Length - i * 4))));
        }
    }
}
