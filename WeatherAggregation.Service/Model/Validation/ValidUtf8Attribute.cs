using System.ComponentModel.DataAnnotations;
using System.Text;

namespace Weather_Agg.Services.Model.Validation;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class ValidUtf8Attribute : ValidationAttribute
{
    private const int MaxBytes = 100;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public ValidUtf8Attribute()
        : base("The {0} field must contain between 1 and 100 UTF-8 bytes.")
    {
    }

    public override bool IsValid(object? value)
    {
        if (value is null)
        {
            return true;
        }

        if (value is not string text)
        {
            return false;
        }

        try
        {
            var byteCount = StrictUtf8.GetByteCount(text);
            return byteCount is >= 1 and <= MaxBytes;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}
