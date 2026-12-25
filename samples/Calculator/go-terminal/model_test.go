package terminal

import (
	"testing"

	tea "github.com/charmbracelet/bubbletea"
)

// send gives the model a message, and then what its command sends.
func send(m Model, msg tea.Msg) Model {
	next, command := m.Update(msg)
	if command != nil {
		next, _ = next.Update(command())
	}

	return next.(Model)
}

func write(m Model, text string) Model {
	for _, r := range text {
		if r == ' ' {
			m = send(m, tea.KeyMsg{Type: tea.KeySpace})
		} else {
			m = send(m, tea.KeyMsg{Type: tea.KeyRunes, Runes: []rune{r}})
		}
	}

	return m
}

func ask(m Model, question string) Model {
	return send(write(m, question), tea.KeyMsg{Type: tea.KeyEnter})
}

func TestAnswersQuestions(t *testing.T) {
	m := ask(NewModel(), "2 * 3")
	if m.Answer != 6 || m.Busy || m.Input != "" || m.View() != "6\n> " {
		t.Fatalf("got %+v", m)
	}

	if m = ask(m, "ans + 1"); m.Answer != 7 {
		t.Fatalf("got %g", m.Answer)
	}
}

func TestReportsAMistakeUntilTheNextQuestion(t *testing.T) {
	m := ask(ask(NewModel(), "3"), "1 / 0")
	if m.Err == nil || m.Answer != 3 || m.Busy {
		t.Fatalf("got %+v", m)
	}

	if view := write(m, "4").View(); view != m.Err.Error()+"\n> 4" {
		t.Fatalf("got %q", view)
	}

	if m = ask(m, "4"); m.Err != nil {
		t.Fatalf("got %v", m.Err)
	}
}

func TestBackspaceTakesTheLastCharacter(t *testing.T) {
	m := send(write(NewModel(), "12"), tea.KeyMsg{Type: tea.KeyBackspace})
	if m.Input != "1" {
		t.Fatalf("got %q", m.Input)
	}

	m = send(send(m, tea.KeyMsg{Type: tea.KeyBackspace}), tea.KeyMsg{Type: tea.KeyBackspace})
	if m.Input != "" {
		t.Fatalf("got %q", m.Input)
	}
}

func TestAsksOneQuestionAtATime(t *testing.T) {
	busy, command := write(NewModel(), "1").Update(tea.KeyMsg{Type: tea.KeyEnter})
	if command == nil || !busy.(Model).Busy {
		t.Fatalf("got %+v", busy)
	}

	if _, command = write(busy.(Model), "2").Update(tea.KeyMsg{Type: tea.KeyEnter}); command != nil {
		t.Fatal("asked two questions")
	}

	if _, command = write(NewModel(), " ").Update(tea.KeyMsg{Type: tea.KeyEnter}); command != nil {
		t.Fatal("asked nothing")
	}
}

func TestQuits(t *testing.T) {
	_, command := NewModel().Update(tea.KeyMsg{Type: tea.KeyEsc})
	if command == nil {
		t.Fatal("no command")
	}

	if _, quits := command().(tea.QuitMsg); !quits {
		t.Fatal("does not quit")
	}
}

func TestStartsWithATitle(t *testing.T) {
	if command := NewModel().Init(); command == nil || command() == nil {
		t.Fatal("no title")
	}
}
