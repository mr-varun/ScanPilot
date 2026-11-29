namespace ScanPilot.Drivers.Wia;

/// <summary>Values from wia.h / wiadef.h.</summary>
internal static class WiaConstants
{
    public const int ScannerDeviceType = 1;

    // Device properties
    public const int DocumentHandlingCapabilities = 3086;
    public const int DocumentHandlingStatus = 3087;
    public const int DocumentHandlingSelect = 3088;
    public const int Pages = 3096;

    // Item properties
    public const int DataType = 4103;
    public const int CurrentIntent = 6146;
    public const int HorizontalResolution = 6147;
    public const int VerticalResolution = 6148;
    public const int HorizontalStart = 6149;
    public const int VerticalStart = 6150;
    public const int HorizontalExtent = 6151;
    public const int VerticalExtent = 6152;
    public const int Brightness = 6154;
    public const int Contrast = 6155;

    // WIA_DPS_DOCUMENT_HANDLING_CAPABILITIES
    public const int CapFeed = 0x01;
    public const int CapFlat = 0x02;
    public const int CapDuplex = 0x04;

    // WIA_DPS_DOCUMENT_HANDLING_SELECT
    public const int SelectFeeder = 0x001;
    public const int SelectFlatbed = 0x002;
    public const int SelectDuplex = 0x004;

    // WIA_IPS_CUR_INTENT
    public const int IntentColor = 0x1;
    public const int IntentGrayscale = 0x2;
    public const int IntentText = 0x4;

    // WIA_IPA_DATATYPE
    public const int DataTypeThreshold = 0;
    public const int DataTypeGrayscale = 2;
    public const int DataTypeColor = 3;

    // Property SubType (WIA Automation WiaSubType)
    public const int SubTypeRange = 1;
    public const int SubTypeList = 2;

    public const string FormatBmp = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";
}

/// <summary>WIA HRESULTs turned into messages a normal person can act on.</summary>
public static class WiaErrors
{
    public const int GeneralError = unchecked((int)0x80210001);
    public const int PaperJam = unchecked((int)0x80210002);
    public const int PaperEmpty = unchecked((int)0x80210003);
    public const int PaperProblem = unchecked((int)0x80210004);
    public const int Offline = unchecked((int)0x80210005);
    public const int Busy = unchecked((int)0x80210006);
    public const int WarmingUp = unchecked((int)0x80210007);
    public const int UserIntervention = unchecked((int)0x80210008);
    public const int ItemDeleted = unchecked((int)0x80210009);
    public const int DeviceCommunication = unchecked((int)0x8021000A);
    public const int InvalidCommand = unchecked((int)0x8021000B);
    public const int IncorrectHardwareSetting = unchecked((int)0x8021000C);
    public const int DeviceLocked = unchecked((int)0x8021000D);
    public const int ExceptionInDriver = unchecked((int)0x8021000E);
    public const int InvalidDriverResponse = unchecked((int)0x8021000F);
    public const int NoDeviceAvailable = unchecked((int)0x80210015);
    public const int CoverOpen = unchecked((int)0x80210016);
    public const int LampOff = unchecked((int)0x80210017);
    public const int MultiFeed = unchecked((int)0x80210020);

    public static string ToUserMessage(int hresult, string scannerName) => hresult switch
    {
        PaperJam => $"Paper is jammed in {scannerName}. Open the feeder, remove the paper, then try again.",
        PaperEmpty => "There is no paper in the document feeder. Load the pages (face as shown on the feeder) and try again, or switch to Flatbed.",
        PaperProblem => "The scanner reports a paper problem. Check the paper is straight and not stapled, then try again.",
        MultiFeed => "Several sheets went through at once. Fan the stack, load it again and retry.",
        Offline or NoDeviceAvailable or DeviceCommunication =>
            $"{scannerName} is not responding. Check it is switched on, not asleep, and connected (USB cable or same Wi-Fi), then press Refresh.",
        Busy or DeviceLocked => $"{scannerName} is busy (maybe another program is using it). Close other scan programs and try again.",
        WarmingUp => $"{scannerName} is warming up. Wait a few seconds and try again.",
        CoverOpen => $"The cover of {scannerName} is open. Close it and try again.",
        LampOff => $"The lamp of {scannerName} is off. Wait a moment for it to switch on, or restart the scanner.",
        UserIntervention => $"{scannerName} needs attention. Check its display or lights, then try again.",
        IncorrectHardwareSetting or InvalidCommand =>
            $"{scannerName} did not accept these settings. Try a lower resolution or another color mode.",
        ExceptionInDriver or InvalidDriverResponse =>
            $"The driver of {scannerName} failed. Restart the scanner; if it keeps happening, reinstall the driver from the maker's website.",
        ItemDeleted => $"{scannerName} was disconnected during the scan. Reconnect it and press Refresh.",
        _ => $"{scannerName} reported an error (0x{hresult:X8}). Restart the scanner and try again.",
    };
}
