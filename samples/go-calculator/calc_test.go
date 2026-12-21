package calculator

import "testing"

func TestAdd(t *testing.T) {
	if got := Add(2, 3); got != 5 {
		t.Fatalf("Add(2, 3) = %d", got)
	}
}

func TestDivide(t *testing.T) {
	if got, err := Divide(6, 3); err != nil || got != 2 {
		t.Fatalf("Divide(6, 3) = %v, %v", got, err)
	}
	if _, err := Divide(1, 0); err == nil {
		t.Fatal("Divide(1, 0) should fail")
	}
}

func TestIsEven(t *testing.T) {
	if !IsEven(4) {
		t.Fatal("4 is even")
	}
}

func TestClamp(t *testing.T) {
	for _, c := range []struct{ value, want int }{{5, 5}, {-5, 0}, {15, 10}} {
		if got := Clamp(c.value, 0, 10); got != c.want {
			t.Fatalf("Clamp(%d) = %d", c.value, got)
		}
	}
}

func TestDescribe(t *testing.T) {
	if got := Describe(-1); got != "negative" {
		t.Fatal(got)
	}
	if got := Describe(3); got != "positive 3" {
		t.Fatal(got)
	}
}

func TestPower(t *testing.T) {
	if got := Power(2, 10); got != 1024 {
		t.Fatalf("Power(2, 10) = %d", got)
	}
}
