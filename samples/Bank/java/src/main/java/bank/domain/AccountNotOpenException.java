package bank.domain;

import java.util.UUID;

/** Thrown when an operation needs an account that is not open. */
public final class AccountNotOpenException extends DomainException {
    private static final long serialVersionUID = 1L;

    public AccountNotOpenException(UUID account, AccountStatus status) {
        super("Account " + account + " is " + status.label() + ".");
    }
}
