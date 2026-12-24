#ifndef SUPPORT_TEXT_H
#define SUPPORT_TEXT_H

#include <stdbool.h>
#include <stddef.h>

// A short text by value, for amounts, rates and dates.
typedef struct {
    char text[40];
} ShortText;

// A text that grows. Start with {0}; the owner frees text.
typedef struct {
    char *text;
    size_t length;
} TextBuffer;

// The number of characters of a text in UTF-8; NULL has none.
size_t text_length(const char *text);

// Whether a text has nothing but white space.
bool text_is_blank(const char *text);

// Copies a text without the white space around it, cut off at size - 1 bytes.
void text_trim(char *target, size_t size, const char *text);

// Adds formatted text at the end.
#if defined(__GNUC__)
__attribute__((format(printf, 2, 3)))
#endif
void text_append(TextBuffer *buffer, const char *format, ...);

#endif
