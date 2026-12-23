package infrastructure

import (
	"slices"
	"sync"
	"time"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// store is an in-memory table with an optional simulated latency, safe for use by several goroutines.
// It lists its items in the order they were first put.
type store[T any] struct {
	latency time.Duration
	mutex   sync.RWMutex
	items   map[uuid.UUID]T
	order   []uuid.UUID
}

func newStore[T any](options Options) *store[T] {
	return &store[T]{latency: options.Latency, items: map[uuid.UUID]T{}}
}

func (s *store[T]) delay() {
	if s.latency > 0 {
		time.Sleep(s.latency)
	}
}

func (s *store[T]) find(id uuid.UUID) (T, bool) {
	s.delay()
	s.mutex.RLock()
	defer s.mutex.RUnlock()
	item, ok := s.items[id]
	return item, ok
}

func (s *store[T]) put(id uuid.UUID, item T) {
	s.delay()
	s.mutex.Lock()
	defer s.mutex.Unlock()
	if _, ok := s.items[id]; !ok {
		s.order = append(s.order, id)
	}

	s.items[id] = item
}

func (s *store[T]) where(matches func(item T) bool) []T {
	s.delay()
	s.mutex.RLock()
	defer s.mutex.RUnlock()
	var found []T
	for _, id := range s.order {
		if item := s.items[id]; matches(item) {
			found = append(found, item)
		}
	}

	return found
}

func (s *store[T]) all() []T {
	return s.where(func(T) bool { return true })
}

// CustomerRepository keeps the customers in memory.
type CustomerRepository struct {
	customers *store[domain.Customer]
}

// NewCustomerRepository makes an empty repository.
func NewCustomerRepository(options Options) *CustomerRepository {
	return &CustomerRepository{newStore[domain.Customer](options)}
}

// Get finds a customer.
func (r *CustomerRepository) Get(id uuid.UUID) (domain.Customer, bool) { return r.customers.find(id) }

// Add keeps a new customer.
func (r *CustomerRepository) Add(customer domain.Customer) { r.customers.put(customer.ID, customer) }

// Update replaces a customer.
func (r *CustomerRepository) Update(customer domain.Customer) { r.customers.put(customer.ID, customer) }

// All lists the customers.
func (r *CustomerRepository) All() []domain.Customer { return r.customers.all() }

// AccountRepository keeps the accounts in memory.
type AccountRepository struct {
	accounts *store[*domain.Account]
}

// NewAccountRepository makes an empty repository.
func NewAccountRepository(options Options) *AccountRepository {
	return &AccountRepository{newStore[*domain.Account](options)}
}

// Get finds an account.
func (r *AccountRepository) Get(id uuid.UUID) (*domain.Account, bool) { return r.accounts.find(id) }

// Add keeps a new account.
func (r *AccountRepository) Add(account *domain.Account) { r.accounts.put(account.ID, account) }

// ByCustomer lists the accounts of a customer.
func (r *AccountRepository) ByCustomer(customerID uuid.UUID) []*domain.Account {
	return r.accounts.where(func(a *domain.Account) bool { return a.CustomerID == customerID })
}

// All lists the accounts.
func (r *AccountRepository) All() []*domain.Account { return r.accounts.all() }

// Ledger keeps the bookings in memory.
type Ledger struct {
	entries *store[domain.LedgerEntry]
}

// NewLedger makes an empty ledger.
func NewLedger(options Options) *Ledger {
	return &Ledger{newStore[domain.LedgerEntry](options)}
}

// Post keeps a booking.
func (l *Ledger) Post(entry domain.LedgerEntry) { l.entries.put(entry.ID, entry) }

// ForAccount lists the bookings of an account, the oldest first.
func (l *Ledger) ForAccount(accountID uuid.UUID) []domain.LedgerEntry {
	entries := l.entries.where(func(e domain.LedgerEntry) bool { return e.AccountID == accountID })
	slices.SortStableFunc(entries, func(a, b domain.LedgerEntry) int { return a.BookedAt.Compare(b.BookedAt) })
	return entries
}

// ContractRepository keeps the contracts of one product in memory.
type ContractRepository struct {
	product   string
	contracts *store[application.ProductContract]
}

// NewContractRepository makes an empty repository for a product.
func NewContractRepository(product string, options Options) *ContractRepository {
	return &ContractRepository{product, newStore[application.ProductContract](options)}
}

// Product is the code of the product.
func (r *ContractRepository) Product() string { return r.product }

// Add keeps a new contract.
func (r *ContractRepository) Add(contract application.ProductContract) {
	r.contracts.put(contract.ID, contract)
}

// All lists the contracts.
func (r *ContractRepository) All() []application.ProductContract { return r.contracts.all() }

// ByCustomer lists the contracts of a customer.
func (r *ContractRepository) ByCustomer(customerID uuid.UUID) []application.ProductContract {
	return r.contracts.where(func(c application.ProductContract) bool { return c.CustomerID == customerID })
}

// Notification is a message sent to a customer.
type Notification struct {
	CustomerID uuid.UUID
	Template   string
	Values     map[string]string
}

// NotificationSender keeps sent notifications, so tests and the back office can read them.
type NotificationSender struct {
	mutex sync.Mutex
	sent  []Notification
}

// Send keeps a notification.
func (n *NotificationSender) Send(customerID uuid.UUID, template string, values map[string]string) {
	n.mutex.Lock()
	defer n.mutex.Unlock()
	n.sent = append(n.sent, Notification{customerID, template, values})
}

// Sent lists the notifications, the oldest first.
func (n *NotificationSender) Sent() []Notification {
	n.mutex.Lock()
	defer n.mutex.Unlock()
	return slices.Clone(n.sent)
}

// ExchangeRates quotes from a fixed table.
type ExchangeRates struct{}

// toEuro is what one unit of a currency is worth in euro.
var toEuro = map[string]domain.Rate{
	"USD": 920_000,
	"GBP": 1_170_000,
	"CHF": 1_050_000,
	"SEK": 87_000,
	"JPY": 6_100,
}

// Rate quotes a rate to 6 decimals; false without one.
func (ExchangeRates) Rate(from, to string) (domain.Rate, bool) {
	if from == to {
		return domain.RateScale, true
	}

	fromRate, fromKnown := toEuro[from]
	toRate, toKnown := toEuro[to]
	switch {
	case to == "EUR" && fromKnown:
		return fromRate, true
	case from == "EUR" && toKnown:
		return domain.Rate(domain.DivRound(domain.RateScale*domain.RateScale, int64(toRate))), true
	case fromKnown && toKnown:
		return domain.Rate(domain.DivRound(int64(fromRate)*domain.RateScale, int64(toRate))), true
	default:
		return 0, false
	}
}

// Clock is the system clock, or a fixed one.
type Clock struct {
	fixedNow time.Time
}

// NewClock makes the clock.
func NewClock(options Options) Clock {
	return Clock{options.FixedNow}
}

// Now is the current time, in UTC.
func (c Clock) Now() time.Time {
	if c.fixedNow.IsZero() {
		return time.Now().UTC()
	}

	return c.fixedNow
}
