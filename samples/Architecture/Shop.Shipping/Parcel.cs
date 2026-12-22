namespace Shop.Shipping;

public sealed class Parcel(double weight)
{
    public bool IsHeavy => weight > 20;
}
