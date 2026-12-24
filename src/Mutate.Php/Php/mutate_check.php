<?php
// Checks the syntax of the files named in a file, one per line, and prints a JSON array of the errors:
// [{"file", "line", "message"}, ...]. Written by mutate.net for each run; do not edit.

$errors = [];
foreach (file($argv[1], FILE_IGNORE_NEW_LINES | FILE_SKIP_EMPTY_LINES) as $file) {
    try {
        token_get_all((string) file_get_contents($file), TOKEN_PARSE);
    } catch (ParseError $error) {
        $errors[] = ['file' => $file, 'line' => $error->getLine(), 'message' => $error->getMessage()];
    }
}

echo json_encode($errors, JSON_INVALID_UTF8_SUBSTITUTE);
