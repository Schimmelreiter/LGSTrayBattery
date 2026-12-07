namespace LGSTrayPrimitives;

/// <summary>
/// Plausibility checks for what a device reports about itself. A HID++ answer read while a device
/// wakes up or reconnects can be empty, all zeros or the bytes of another report; publishing that
/// creates devices with garbage names and IDs (for example in Home Assistant via MQTT discovery).
/// </summary>
public static class DeviceInfoCheck
{
    /// <summary>A name is usable if it is not blank and contains no control or replacement characters.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.All(c => !char.IsControl(c) && c != '�');

    /// <summary>HID++ serial numbers (feature 0x0003) are printable ASCII.</summary>
    public static bool IsValidSerial(ReadOnlySpan<byte> serial)
    {
        if (serial.IsEmpty)
        {
            return false;
        }

        foreach (byte b in serial)
        {
            if (b < 0x20 || b > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A battery level outside 0-100 % is a misread answer.</summary>
    public static bool IsValidBatteryPercent(double percent) => percent is >= 0 and <= 100;

    /// <summary>
    /// Identifier from the device name that stays the same across program starts
    /// (string.GetHashCode is randomized per process in .NET). FNV-1a, 32 bit.
    /// </summary>
    public static string StableId(string name)
    {
        uint hash = 2166136261;
        foreach (byte b in System.Text.Encoding.UTF8.GetBytes(name))
        {
            hash = (hash ^ b) * 16777619;
        }
        return hash.ToString("X08");
    }

    /// <summary>An identifier made only of zeros (and separators) comes from an empty answer.</summary>
    public static bool IsValidIdentifier(string? identifier) =>
        !string.IsNullOrEmpty(identifier) && identifier.Any(c => c != '0' && c != '-');
}
