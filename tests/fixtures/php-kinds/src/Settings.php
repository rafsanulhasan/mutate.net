<?php

declare(strict_types=1);

namespace Kinds;

final class Settings
{
    public const DEFAULT = 'plain';

    public string $name = 'first';

    public function named(string $prefix, int $times): string
    {
        return str_repeat($prefix, $times) . $this->name . self::DEFAULT;
    }
}
