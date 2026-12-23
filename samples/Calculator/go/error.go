package calculator

import "fmt"

// Error is an expression or operation the calculator cannot work out; the message is meant for its user.
type Error struct {
	Message string
}

func (e *Error) Error() string { return e.Message }

func errorf(format string, args ...any) error {
	return &Error{Message: fmt.Sprintf(format, args...)}
}
