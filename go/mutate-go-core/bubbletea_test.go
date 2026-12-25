package main

import (
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
)

const fakeTea = `package tea

type Msg interface{}

type Cmd func() Msg

type KeyMsg struct{ Key string }

func (k KeyMsg) String() string { return k.Key }

type Model interface{ Update(Msg) (Model, Cmd) }

func Quit() Msg { return nil }
`

const teaApp = `package m

import tea "github.com/charmbracelet/bubbletea"

type model struct{ count int }

type saved struct{ count int }

func (m model) save() tea.Msg { return saved{m.count} }

func (m model) Init() tea.Cmd { return m.save }

func (m model) Update(msg tea.Msg) (tea.Model, tea.Cmd) {
	switch msg := msg.(type) {
	case tea.KeyMsg:
		switch msg.String() {
		case "q":
			return m, tea.Quit
		case "s":
			m.count = 7
			return m, m.save
		}
	case saved:
		m.count = msg.count
	case nil:
		return m, nil
	}
	switch m.count {
	case 9:
		m.count = 0
	}
	return m, nil
}

func update(msg tea.KeyMsg, state model) (model, tea.Cmd) {
	switch {
	case msg.Key == "r":
		state := model{5}
		return state, nil
	}
	return state, nil
}
`

func TestBubbleTeaUpdates(t *testing.T) {
	if _, err := exec.LookPath("go"); err != nil {
		t.Skip("go is not on the PATH")
	}
	root, out := t.TempDir(), t.TempDir()
	write := func(dir, name, text string) {
		path := filepath.Join(dir, name)
		if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(path, []byte(text), 0o644); err != nil {
			t.Fatal(err)
		}
	}
	write(root, "go.mod", "module example.com/m\n\ngo 1.24\n\nrequire github.com/charmbracelet/bubbletea v1.0.0\n\nreplace github.com/charmbracelet/bubbletea => ./tea\n")
	write(root, "tea/go.mod", "module github.com/charmbracelet/bubbletea\n\ngo 1.24\n")
	write(root, "tea/tea.go", fakeTea)
	write(root, "m.go", teaApp)
	result, err := instrument(options{root: root, out: out, goTool: "go", skip: map[int]bool{}})
	if err != nil {
		t.Fatal(err)
	}
	var got []string
	for _, m := range result["mutants"].([]mutantJSON) {
		if strings.HasPrefix(m.MutatorID, "store.") {
			got = append(got, m.MutatorID+": "+strings.Join(strings.Fields(m.OriginalText), " ")+" => "+m.ReplacementText)
		}
	}
	want := []string{
		"store.effect.drop-command: m.save => nil",
		"store.effect.drop-command: tea.Quit => nil",
		"store.reducer.ignore-action: m.count = 7 return m, m.save => return m, nil",
		"store.effect.drop-command: m.save => nil",
		"store.reducer.ignore-action: m.count = msg.count => return m, nil",
		"store.reducer.ignore-action: state := model{5} return state, nil => return state, nil",
	}
	if strings.Join(got, "\n") != strings.Join(want, "\n") {
		t.Fatalf("got\n%s\nwant\n%s", strings.Join(got, "\n"), strings.Join(want, "\n"))
	}

	code, err := os.ReadFile(filepath.Join(out, "m.go"))
	if err != nil {
		t.Fatal(err)
	}
	if strings.Count(string(code), "\n") != strings.Count(teaApp, "\n") {
		t.Fatalf("lines moved:\n%s", code)
	}
	// The mutated package must compile with every mutant in it.
	entries, err := os.ReadDir(out)
	if err != nil {
		t.Fatal(err)
	}
	for _, entry := range entries {
		if text, err := os.ReadFile(filepath.Join(out, entry.Name())); err == nil {
			write(root, entry.Name(), string(text))
		}
	}
	build := exec.Command("go", "build", "./...")
	build.Dir = root
	if output, err := build.CombinedOutput(); err != nil {
		t.Fatalf("%v\n%s\n%s", err, output, code)
	}
}
