package bank.application.foreignexchange;

import bank.application.ProductContract;
import bank.domain.Formats;
import java.time.LocalDate;
import java.util.Comparator;
import java.util.List;
import java.util.Locale;

/** Writes out Foreign Exchange contracts. */
public final class ForeignExchangeMapper {
    private ForeignExchangeMapper() {
    }

    /** Writes out a contract as it stands today. */
    public static ForeignExchangeView toView(ProductContract contract, LocalDate today) {
        return new ForeignExchangeView(
            ForeignExchangeService.PRODUCT_CODE + "-" + contract.id().toString().substring(0, 8).toUpperCase(Locale.ROOT),
            Formats.grouped(contract.amount()),
            Formats.percent(contract.rate()),
            contract.tier().label().toLowerCase(Locale.ROOT),
            term(contract.termMonths()),
            status(contract, today));
    }

    /** Writes out contracts, the largest first. */
    public static List<ForeignExchangeView> toViews(List<ProductContract> contracts, LocalDate today) {
        return contracts.stream()
            .sorted(Comparator.comparing(ProductContract::amount).reversed().thenComparing(ProductContract::startsOn))
            .map(contract -> toView(contract, today))
            .toList();
    }

    private static String term(int months) {
        if (months == 0) {
            return "open-ended";
        }

        if (months == 1) {
            return "1 month";
        }

        if (months < 12) {
            return months + " months";
        }

        if (months % 12 == 0) {
            return months / 12 + " years";
        }

        return months / 12 + " years " + months % 12 + " months";
    }

    private static String status(ProductContract contract, LocalDate today) {
        if (contract.isActiveOn(today)) {
            return "active";
        }

        return today.isBefore(contract.startsOn()) ? "pending" : "ended";
    }
}
