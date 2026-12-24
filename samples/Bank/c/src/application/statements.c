#include "application/statements.h"

#include <stdlib.h>

#include "support/memory.h"
#include "support/text.h"

static void add_line(Statement *statement, const LedgerEntry *entry)
{
    Amount change = ledger_entry_signed_amount(entry);
    statement->closing += change;
    statement->lines[statement->line_count++] = (StatementLine){date_of(entry->booked_at), entry->description, change, statement->closing};
    if (ledger_entry_is_credit(entry)) {
        statement->credits += entry->amount;
    } else {
        statement->debits += entry->amount;
    }

    statement->by_kind[entry->kind] += entry->amount;
}

Status statements_build(const StatementService *service, Id account_id, int year, int month, Statement *statement, Errors *errors)
{
    if (month < 1 || month > 12) {
        return refuse(errors, "month.invalid", "The month must be 1 to 12.");
    }

    if (account_repository_get(service->accounts, account_id) == NULL) {
        return refuse_not_found(errors, "account");
    }

    Date first = date_new(year, month, 1);
    Date next = date_add_months(first, 1);
    LedgerEntryList entries = ledger_for_account(service->ledger, account_id);
    *statement = (Statement){.account_id = account_id, .year = year, .month = month};
    statement->lines = allocate(entries.count, sizeof *statement->lines);
    for (size_t i = 0; i < entries.count; i++) {
        if (date_of(entries.items[i].booked_at) < first) {
            statement->opening += ledger_entry_signed_amount(&entries.items[i]);
        }
    }

    statement->closing = statement->opening;
    for (size_t i = 0; i < entries.count; i++) {
        Date day = date_of(entries.items[i].booked_at);
        if (day >= first && day < next) {
            add_line(statement, &entries.items[i]);
        }
    }

    free(entries.items);
    return BANK_OK;
}

char *statement_render(const Statement *statement)
{
    TextBuffer text = {0};
    text_append(&text, "Statement %d-%02d\n", statement->year, statement->month);
    text_append(&text, "Opening balance %s\n", amount_grouped(statement->opening).text);
    for (size_t i = 0; i < statement->line_count; i++) {
        const StatementLine *line = &statement->lines[i];
        text_append(&text, "%s %-30s %12s %12s\n", date_text(line->date).text, line->description, amount_grouped(line->amount).text, amount_grouped(line->balance).text);
    }

    text_append(&text, "Closing balance %s\n", amount_grouped(statement->closing).text);
    return text.text;
}

void statement_free(Statement *statement)
{
    free(statement->lines);
    *statement = (Statement){0};
}
