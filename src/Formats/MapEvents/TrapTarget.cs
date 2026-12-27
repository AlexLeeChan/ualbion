namespace UAlbion.Formats.MapEvents;

public enum TrapTarget : byte
{
    Leader = 0,
    Party = 1,
    Member = 2, // A certain character, provided that he is in the party
}
