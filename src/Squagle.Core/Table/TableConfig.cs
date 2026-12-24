namespace Squagle.Table;

/// <summary>
/// Where study tables meet. The key is Supabase's public one, made to be shipped inside apps; the messages are sealed
/// before they get there. While the address is empty the app shows nothing about tables.
/// </summary>
public static class TableConfig
{
    public const string ProjectUrl = "";
    public const string PublicKey = "";

    /// <summary>The page a join link opens, with the codes after its "#".</summary>
    public const string WebPage = "https://ukrnguy.github.io/Squagle/table/";

    public static bool Ready => ProjectUrl.Length > 0 && PublicKey.Length > 0;
}
