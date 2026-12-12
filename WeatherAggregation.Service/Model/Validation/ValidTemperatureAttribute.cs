using System.ComponentModel.DataAnnotations;

namespace Weather_Agg.Services.Model.Validation;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class ValidTemperatureAttribute : ValidationAttribute
{
    public ValidTemperatureAttribute()
        : base("The {0} field must be between -99.9 and 99.9 with no more than one fractional digit.")
    {
    }

    public override bool IsValid(object? value)
    {
        if (value is not double temperature || !double.IsFinite(temperature))
        {
            return false;
        }

        return temperature is >= -99.9 and <= 99.9
            && Math.Round(temperature, 1) == temperature;
    }
}
