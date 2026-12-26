namespace UAlbion.Formats.MapEvents;

public enum TextLocation : byte
{
    NoPortrait = 0,
    Visible = 1, // Only for those who can see something. The original thinks everybody always can, so it is the same
    PortraitLeft = 2,
    PortraitLeft2 = 3,
    Conversation = 4, // Show text in main conv window, then show options dlg with BLOK and standard options.
    QuickInfo = 6,
    ConversationQuery = 9, // Show text in main conv window, then show options dlg without standard options.
    PortraitLeft3 = 10, // Not sure how this one differs
    // TextInWindowWithNpcPortrait,
    ConversationOptions = 11, // Offered whenever there is nothing else to answer: BLOK and standard conversation options.
    DefaultQuery = 12, // Same without the standard options
    StandardOptions = 13,
    // DialogQuestion,
    // DialogResponse,
    // AddDefaultDialogOption,
    // ListDefaultDialogOptions
}