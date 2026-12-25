namespace SpaceBattle.Lib
{
    public interface IFuelBurningObject
    {
        int Fuel { get; set; }
        int FuelConsumption { get; }
    }
}
