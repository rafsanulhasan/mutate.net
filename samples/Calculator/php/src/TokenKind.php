<?php

declare(strict_types=1);

namespace Calculator;

/** Tells the pieces of an expression apart. */
enum TokenKind
{
    case Number;
    case Name;
    case Symbol;
    case End;
}
