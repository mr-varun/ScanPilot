using System;
using NTwain.Data;

namespace ScanPilot.TwainWorker
{
    /// <summary>TWAIN condition codes turned into advice a normal person can follow.</summary>
    internal static class ErrorText
    {
        public static string ForStatus(string scanner, ConditionCode code, string action)
        {
            switch (code)
            {
                case ConditionCode.PaperJam:
                    return "Paper is jammed in " + scanner + ". Open the feeder, remove the paper, then try again.";
                case ConditionCode.PaperDoubleFeed:
                    return "Several sheets went through " + scanner + " at once. Fan the stack, load it again and retry.";
                case ConditionCode.NoMedia:
                    return "There is no paper in the document feeder. Load the pages and try again, or switch to Flatbed.";
                case ConditionCode.CheckDeviceOnline:
                case ConditionCode.NoDS:
                    return scanner + " is not responding. Check it is switched on, not asleep, and connected, then press Refresh.";
                case ConditionCode.Interlock:
                    return "A cover or door of " + scanner + " is open. Close it and try again.";
                case ConditionCode.LowMemory:
                    return "Not enough memory to scan. Try a lower resolution or close other programs.";
                case ConditionCode.MaxConnections:
                case ConditionCode.Denied:
                    return scanner + " is busy (maybe another program is using it). Close other scan programs and try again.";
                case ConditionCode.BadValue:
                case ConditionCode.BadCap:
                case ConditionCode.CapUnsupported:
                    return scanner + " did not accept these settings. Try another resolution or color mode, or turn on \"Use the scanner's own window\".";
                default:
                    return "Could not " + action + " " + scanner + " (TWAIN: " + code + "). Restart the scanner and try again; if it keeps happening, turn on \"Use the scanner's own window\".";
            }
        }

        public static string ForException(string scanner, Exception ex) =>
            "The driver of " + scanner + " reported a problem: " + ex.Message;
    }
}
