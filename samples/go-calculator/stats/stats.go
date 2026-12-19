// Package stats sums and searches slices.
package stats

func Sum(values []int) int {
	total := 0
	for i := 0; i < len(values); i++ {
		total += values[i]
	}

	return total
}

// IndexOf returns the index of the first value equal to target, or -1.
func IndexOf(values []int, target int) int {
	index := -1
	for i, value := range values {
		if value == target {
			index = i
			break
		}
	}

	return index
}
