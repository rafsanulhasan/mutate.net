<?php

declare(strict_types=1);

namespace Bank\Domain;

/** Account numbers in IBAN form. */
final class Iban
{
    public static function create(string $country, string $bank, int $number): string
    {
        $country = strtoupper($country);
        $bban = strtoupper($bank) . sprintf('%010d', $number);
        $check = 98 - self::mod97($bban . $country . '00');

        return sprintf('%s%02d%s', $country, $check, $bban);
    }

    /** Checks the length, the characters and the check digits; spaces are ignored. */
    public static function isValid(string $iban): bool
    {
        $compact = strtoupper(str_replace(' ', '', $iban));
        if (strlen($compact) < 15 || strlen($compact) > 34) {
            return false;
        }

        foreach (str_split($compact) as $c) {
            if (!self::isLetter($c) && !self::isDigit($c)) {
                return false;
            }
        }

        return self::mod97(substr($compact, 4) . substr($compact, 0, 4)) === 1;
    }

    /** Reads letters as 10 to 35; the text holds nothing but capital letters and digits. */
    private static function mod97(string $text): int
    {
        $rest = 0;
        foreach (str_split($text) as $c) {
            $rest = self::isLetter($c)
                ? ($rest * 100 + ord($c) - ord('A') + 10) % 97
                : ($rest * 10 + (int) $c) % 97;
        }

        return $rest;
    }

    private static function isLetter(string $c): bool
    {
        return $c >= 'A' && $c <= 'Z';
    }

    private static function isDigit(string $c): bool
    {
        return $c >= '0' && $c <= '9';
    }
}
