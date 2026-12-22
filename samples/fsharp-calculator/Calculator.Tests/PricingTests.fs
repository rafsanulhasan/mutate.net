module FsCalculator.Tests.PricingTests

open Xunit
open FsCalculator
open FsCalculator.Pricing

let apple = { Name = "apple"; Price = 2.0m; Quantity = 3 }
let pear = { Name = "pear"; Price = 50.0m; Quantity = 1 }

[<Fact>]
let ``lineTotal multiplies price and quantity`` () = Assert.Equal(6.0m, lineTotal apple)

[<Fact>]
let ``total sums the lines`` () = Assert.Equal(56.0m, total [ apple; pear ])

[<Fact>]
let ``discount above 100`` () = Assert.Equal(15.0m, discount 150.0m)

[<Fact>]
let ``label shows the quantity`` () = Assert.Equal("apple x3", label apple)

[<Fact>]
let ``greeting`` () = Assert.Equal("Hello, Ann", greeting "Ann")

[<Fact>]
let ``describe`` () =
    Assert.Equal("empty", describe [])
    Assert.Equal("2 items", describe [ apple; pear ])

[<Fact>]
let ``expensive`` () = Assert.Equal<string list>([ "pear" ], expensive 10.0m [ apple; pear ])

[<Fact>]
let ``fullName`` () = Assert.Equal("Ada Lovelace", fullName "Ada" "Lovelace")

[<Fact>]
let ``joinCodes`` () = Assert.Equal("AB", joinCodes "A" "B")
