namespace UAlbion.Formats.MapEvents;

public enum QueryOperation : byte
{
    NonZero = 0,        // Always false
    LessThan = 1,           // LT <
    LessThanOrEqual = 2,    // LE <=
    Equals = 3,             // EQ ==
    GreaterThanOrEqual = 4, // GE >=
    GreaterThan = 5,        // GT >
    AlwaysFalse2 = 6,
}