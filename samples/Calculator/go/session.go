package calculator

import (
	"math"
	"strings"
)

// HistoryLimit is the number of lines a session remembers.
const HistoryLimit = 20

// HistoryEntry is one line of the history.
type HistoryEntry struct {
	Expression string
	Result     float64
}

// Session is a calculator as its user sees it: expressions, variables, the last answer, a memory key and a history.
type Session struct {
	variables map[string]float64
	history   []HistoryEntry
	memory    float64
}

// NewSession makes a session that knows pi and e.
func NewSession() *Session {
	return &Session{variables: map[string]float64{"pi": math.Pi, "e": math.E, "ans": 0}}
}

// Memory is the value under the memory key.
func (s *Session) Memory() float64 { return s.memory }

// Answer is the last answer.
func (s *Session) Answer() float64 { return s.variables["ans"] }

// History is the lines worked out so far, the oldest first.
func (s *Session) History() []HistoryEntry { return s.history }

// Evaluate works out "1 + 2", or "x = 1 + 2", which also keeps the result as x.
func (s *Session) Evaluate(expression string) (float64, error) {
	tokens, err := Tokenize(expression)
	if err != nil {
		return 0, err
	}

	name := tokens[0].Text
	assigns := len(tokens) > 2 && tokens[0].Kind == TokenName && tokens[1].Text == "="
	if assigns {
		if isReserved(name) {
			return 0, errorf("'%s' cannot be changed", name)
		}

		tokens = tokens[2:]
	}

	result, err := NewParser(tokens, s.variables).Evaluate()
	if err != nil {
		return 0, err
	}

	if assigns {
		s.variables[name] = result
	}

	s.variables["ans"] = result
	s.remember(HistoryEntry{strings.TrimSpace(expression), result})
	return result, nil
}

// MemoryAdd adds the last answer to the memory.
func (s *Session) MemoryAdd() { s.memory += s.Answer() }

// MemorySubtract takes the last answer off the memory.
func (s *Session) MemorySubtract() { s.memory -= s.Answer() }

// MemoryClear sets the memory to 0.
func (s *Session) MemoryClear() { s.memory = 0 }

// MemoryRecall makes the memory the last answer.
func (s *Session) MemoryRecall() float64 {
	s.variables["ans"] = s.memory
	return s.memory
}

// ClearHistory forgets every line.
func (s *Session) ClearHistory() { s.history = nil }

func isReserved(name string) bool {
	return name == "pi" || name == "e" || name == "ans"
}

func (s *Session) remember(entry HistoryEntry) {
	s.history = append(s.history, entry)
	if len(s.history) > HistoryLimit {
		s.history = s.history[1:]
	}
}
