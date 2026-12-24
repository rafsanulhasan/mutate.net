#pragma once

#include <cstddef>
#include <string>
#include <string_view>
#include <vector>

#include "calculator/parser.hpp"

namespace calculator {

/// The number of lines a session remembers.
inline constexpr std::size_t history_limit = 20;

/// One line of the history.
struct HistoryEntry {
    std::string expression;
    double result;

    friend bool operator==(const HistoryEntry&, const HistoryEntry&) = default;
};

/// A calculator as its user sees it: expressions, variables, the last answer, a memory key and a history.
class Session {
public:
    /// A new session knows pi and e.
    Session();

    double memory() const { return memory_; }

    /// The last answer.
    double answer() const { return variables_.at("ans"); }

    /// The lines worked out so far, the oldest first.
    const std::vector<HistoryEntry>& history() const { return history_; }

    /// Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x.
    double evaluate(std::string_view expression);

    /// Adds the last answer to the memory.
    void memory_add() { memory_ += answer(); }

    /// Takes the last answer off the memory.
    void memory_subtract() { memory_ -= answer(); }

    void memory_clear() { memory_ = 0; }

    /// Makes the memory the last answer.
    double memory_recall();

    void clear_history() { history_.clear(); }

private:
    void remember(HistoryEntry entry);

    Variables variables_;
    std::vector<HistoryEntry> history_;
    double memory_ = 0;
};

}  // namespace calculator
