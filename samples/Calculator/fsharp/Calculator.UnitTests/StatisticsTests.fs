module Calculator.UnitTests.StatisticsTests

open Calculator
open Xunit

[<Fact>]
let ``Sums and averages`` () =
    Assert.Equal(10.0, Statistics.sum [ 1.0; 2.0; 3.0; 4.0 ])
    Assert.Equal(0.0, Statistics.sum [])
    Assert.Equal(2.5, Statistics.mean [ 1.0; 2.0; 3.0; 4.0 ])

[<Fact>]
let ``The median is the middle or the mean of the two middle values`` () =
    Assert.Equal(3.0, Statistics.median [ 5.0; 3.0; 1.0 ])
    Assert.Equal(4.0, Statistics.median [ 9.0; 1.0; 3.0; 5.0 ])

[<Fact>]
let ``Measures spread`` () =
    let values = [ 2.0; 4.0; 4.0; 4.0; 5.0; 5.0; 7.0; 9.0 ]
    Assert.Equal(4.0, Statistics.variance values)
    Assert.Equal(2.0, Statistics.standardDeviation values)

[<Fact>]
let ``Finds the ends`` () =
    Assert.Equal(-1.0, Statistics.smallest [ 2.0; -1.0; 4.0 ])
    Assert.Equal(4.0, Statistics.largest [ 2.0; 4.0; -1.0 ])

[<Fact>]
let ``Needs values`` () =
    let figures =
        [
            Statistics.mean
            Statistics.median
            Statistics.variance
            Statistics.smallest
            Statistics.largest
        ]

    for figure in figures do
        Assert.Throws<CalculatorException>(fun () -> figure [] |> ignore) |> ignore
