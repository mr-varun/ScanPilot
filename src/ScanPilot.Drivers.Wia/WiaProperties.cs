using System.Runtime.InteropServices;

namespace ScanPilot.Drivers.Wia;

/// <summary>Helpers for late-bound WIA Automation property collections (1-based, dynamic).</summary>
internal static class WiaProperties
{
    public static dynamic? Find(dynamic properties, int propertyId)
    {
        int count = properties.Count;
        for (var i = 1; i <= count; i++)
        {
            var property = properties[i];
            if ((int)property.PropertyID == propertyId)
            {
                return property;
            }
        }

        return null;
    }

    public static dynamic? FindByName(dynamic properties, string name)
    {
        try
        {
            return properties[name];
        }
        catch (COMException)
        {
            return null;
        }
    }

    public static int? GetInt(dynamic properties, int propertyId)
    {
        var property = Find(properties, propertyId);
        if (property is null)
        {
            return null;
        }

        try
        {
            return Convert.ToInt32(property.Value);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Sets a property if the device has it. Returns false when missing or rejected.</summary>
    public static bool TrySet(dynamic properties, int propertyId, int value)
    {
        var property = Find(properties, propertyId);
        if (property is null)
        {
            return false;
        }

        try
        {
            property.Value = value;
            return true;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>Valid values of a property: the list, a range (min/max/step), or just its current value.</summary>
    public static WiaValueSet? ReadValueSet(dynamic properties, int propertyId)
    {
        var property = Find(properties, propertyId);
        if (property is null)
        {
            return null;
        }

        try
        {
            int subType = property.SubType;
            if (subType == WiaConstants.SubTypeRange)
            {
                return WiaValueSet.Range(
                    Convert.ToInt32(property.SubTypeMin),
                    Convert.ToInt32(property.SubTypeMax),
                    Convert.ToInt32(property.SubTypeStep));
            }

            if (subType == WiaConstants.SubTypeList)
            {
                var values = new List<int>();
                var vector = property.SubTypeValues;
                int count = vector.Count;
                for (var i = 1; i <= count; i++)
                {
                    values.Add(Convert.ToInt32(vector[i]));
                }

                return WiaValueSet.List(values);
            }

            return WiaValueSet.List([Convert.ToInt32(property.Value)]);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FormatException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return null;
        }
    }
}

/// <summary>Allowed values for a WIA property.</summary>
public sealed record WiaValueSet(IReadOnlyList<int>? Values, int Min, int Max, int Step)
{
    public static WiaValueSet List(IReadOnlyList<int> values) =>
        new(values, values.Count > 0 ? values.Min() : 0, values.Count > 0 ? values.Max() : 0, 0);

    public static WiaValueSet Range(int min, int max, int step) => new(null, min, max, step);

    public bool Allows(int value)
    {
        if (Values is not null)
        {
            return Values.Contains(value);
        }

        return value >= Min && value <= Max && (Step <= 1 || (value - Min) % Step == 0);
    }

    /// <summary>The allowed value nearest to <paramref name="wanted"/>.</summary>
    public int Nearest(int wanted)
    {
        if (Values is { Count: > 0 })
        {
            return Values.OrderBy(v => Math.Abs(v - wanted)).First();
        }

        var clamped = Math.Clamp(wanted, Min, Max);
        if (Step > 1)
        {
            clamped = Min + ((int)Math.Round((clamped - Min) / (double)Step) * Step);
            clamped = Math.Min(clamped, Max);
        }

        return clamped;
    }

    /// <summary>Maps -100..100 (ScanPilot's scale) to this property's range.</summary>
    public int MapPercent(int percent)
    {
        var mid = (Min + Max) / 2.0;
        var value = percent >= 0 ? mid + ((Max - mid) * percent / 100.0) : mid + ((mid - Min) * percent / 100.0);
        return Nearest((int)Math.Round(value));
    }
}
