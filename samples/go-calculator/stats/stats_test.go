package stats_test

import (
	"testing"

	"example.com/calculator/stats"
)

func TestSum(t *testing.T) {
	if got := stats.Sum([]int{1, 2, 3}); got != 6 {
		t.Fatalf("Sum = %d", got)
	}
}

func TestIndexOf(t *testing.T) {
	if got := stats.IndexOf([]int{4, 7, 7}, 7); got != 1 {
		t.Fatalf("IndexOf = %d", got)
	}
}
