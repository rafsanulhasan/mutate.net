<?php

declare(strict_types=1);

namespace Kinds;

final class Square extends Shape
{
    protected function sides(): int
    {
        return 4;
    }

    protected function label(): string
    {
        return '[' . parent::label() . ']';
    }
}
