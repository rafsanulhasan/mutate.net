package shop

/** Kotlin code: only its compiled classes can be mutated. */
class Prices(private val discount: Int) {
    var changes = 0
        private set

    fun price(amount: Int, unit: Int): Int {
        val total = amount * unit
        return if (total > 100 && discount != 0) total - total / discount else total
    }

    fun sum(prices: List<Int>): Int {
        var sum = 0
        for (price in prices) {
            sum += price
        }
        return sum
    }

    fun nested(a: Int, b: Int, c: Int): Int = a - (b - c)

    fun half(value: Double): Boolean = value < 0.5

    fun flags(a: Int): Int = (a and 6) or (a shl 3)

    fun isFree(code: String): Boolean = code == "FREE"

    fun change(): Prices {
        record()
        return this
    }

    fun find(prices: IntArray, wanted: Int): Int {
        var i = 0
        while (i < prices.size) {
            if (prices[i] == wanted) return i
            i++
        }
        return -1
    }

    fun label(open: Boolean): String = if (open) "open" else ""

    fun always(): Boolean = true

    private fun record() {
        changes++
    }
}
