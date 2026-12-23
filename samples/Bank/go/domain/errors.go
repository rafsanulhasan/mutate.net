package domain

import (
	"errors"
	"slices"
	"strings"
)

// Error is a validation or business error, by code.
type Error struct {
	Code    string
	Message string
}

func (e Error) Error() string { return e.Message }

// NewError makes an error with a code.
func NewError(code, message string) Error {
	return Error{Code: code, Message: message}
}

// NotFound says that something was not found.
func NotFound(what string) Error {
	return NewError(what+".notFound", what+" was not found.")
}

// Errors is every rule a request breaks.
type Errors []Error

func (e Errors) Error() string {
	messages := make([]string, len(e))
	for i, err := range e {
		messages[i] = err.Message
	}

	return strings.Join(messages, " ")
}

// HasCode reports whether err is, or holds, an error with a code.
func HasCode(err error, code string) bool {
	var list Errors
	if errors.As(err, &list) {
		return slices.ContainsFunc(list, func(e Error) bool { return e.Code == code })
	}

	var single Error
	return errors.As(err, &single) && single.Code == code
}
