namespace ConsoleBookingApp.Configuration;

public class MyFirstClass
{
    public const string MyFirstClassSegmentName = "FirstOptions";

    public required string Option1 { get; set; }
    public int Option2 { get; set; }
}

public class SecondOptions
{
    public const string SecondSegmentName = "SecondOptions";

    public required string SettingOne { get; set; }
    public int SettingTwo { get; set; }
}

public class UserInterfaceOptions
{
    public const string SectionName = "UserInterface";

    public string CommandPrompt { get; set; } = string.Empty;

    /// <summary>Command name to alias, for example "Availability": "Availa".</summary>
    public Dictionary<string, string> CommandsAliases { get; set; } = new();
}
