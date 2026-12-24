#include "support/text.h"

#include <ctype.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "support/memory.h"

size_t text_length(const char *text)
{
    size_t length = 0;
    for (; text != NULL && *text != '\0'; text++) {
        // The bytes 10xxxxxx go on with a character.
        if ((*text & 0xC0) != 0x80) {
            length++;
        }
    }

    return length;
}

static const char *skip_space(const char *text)
{
    while (isspace((unsigned char)*text)) {
        text++;
    }

    return text;
}

bool text_is_blank(const char *text)
{
    return *skip_space(text) == '\0';
}

void text_trim(char *target, size_t size, const char *text)
{
    snprintf(target, size, "%s", skip_space(text));
    size_t length = strlen(target);
    while (length > 0 && isspace((unsigned char)target[length - 1])) {
        length--;
    }

    target[length] = '\0';
}

void text_append(TextBuffer *buffer, const char *format, ...)
{
    va_list arguments;
    va_start(arguments, format);
    va_list again;
    va_copy(again, arguments);
    size_t added = (size_t)vsnprintf(NULL, 0, format, arguments);
    va_end(arguments);

    char *text = allocate(buffer->length + added + 1, 1);
    if (buffer->text != NULL) {
        memcpy(text, buffer->text, buffer->length);
        free(buffer->text);
    }

    vsnprintf(text + buffer->length, added + 1, format, again);
    va_end(again);
    buffer->text = text;
    buffer->length += added;
}
