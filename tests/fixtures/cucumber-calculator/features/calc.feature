Feature: calc

  Scenario: adds
    When I add 2 and 3
    Then the result is 5

  Scenario: divides
    When I divide 6 by 3
    Then the result is 2

  Scenario: throws on division by zero
    When I divide 1 by 0
    Then it fails with "Division by zero"

  Scenario: keeps values in range
    When I clamp 5 between 0 and 10
    Then the result is 5

  Scenario: describes zero
    When I describe 0
    Then the text is "zero"

  Scenario: has a limit of one hundred
    When I take the limit
    Then the result is 100

  Scenario: sums
    When I sum 1, 2 and 3
    Then the result is 6
