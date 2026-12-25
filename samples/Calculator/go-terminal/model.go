// Package terminal is the calculator in a terminal, with Bubble Tea.
package terminal

import (
	"fmt"
	"strings"

	"example.com/calculator"
	tea "github.com/charmbracelet/bubbletea"
)

// Model is what the terminal shows. It is a value: Update gives a new one and leaves the old one alone.
type Model struct {
	session *calculator.Session
	Input   string
	Answer  float64
	Err     error
	// Busy is true from the question to its answer.
	Busy bool
}

type answered struct{ result float64 }

type failed struct{ err error }

// NewModel makes a model with an empty input.
func NewModel() Model { return Model{session: calculator.NewSession()} }

// Init sets the title of the window.
func (m Model) Init() tea.Cmd { return tea.SetWindowTitle("Calculator") }

// Update gives the next model, and the work that belongs to it.
func (m Model) Update(msg tea.Msg) (tea.Model, tea.Cmd) {
	switch msg := msg.(type) {
	case tea.KeyMsg:
		switch msg.Type {
		case tea.KeyCtrlC, tea.KeyEsc:
			return m, tea.Quit
		case tea.KeyEnter:
			if m.Busy || strings.TrimSpace(m.Input) == "" {
				return m, nil
			}

			question := m.Input
			m.Input, m.Err, m.Busy = "", nil, true
			return m, m.evaluate(question)
		case tea.KeyBackspace:
			if m.Input != "" {
				m.Input = m.Input[:len(m.Input)-1]
			}
		case tea.KeySpace:
			m.Input += " "
		case tea.KeyRunes:
			m.Input += string(msg.Runes)
		}
	case answered:
		m.Answer, m.Busy = msg.result, false
	case failed:
		m.Err, m.Busy = msg.err, false
	}

	return m, nil
}

// View draws the model.
func (m Model) View() string {
	if m.Err != nil {
		return fmt.Sprintf("%v\n> %s", m.Err, m.Input)
	}

	return fmt.Sprintf("%g\n> %s", m.Answer, m.Input)
}

func (m Model) evaluate(expression string) tea.Cmd {
	return func() tea.Msg {
		result, err := m.session.Evaluate(expression)
		if err != nil {
			return failed{err}
		}

		return answered{result}
	}
}
