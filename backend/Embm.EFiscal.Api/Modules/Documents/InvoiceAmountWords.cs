namespace Embm.EFiscal.Api.Modules.Documents;

internal static class InvoiceAmountWords
{
    private static readonly string[] Small = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine",
        "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
    private static readonly string[] Places = ["", " thousand", " million", " billion", " trillion", " quadrillion"];

    internal static string Format(decimal amount, string currency, int precision)
    {
        var rounded = Math.Round(amount, precision, MidpointRounding.AwayFromZero);
        var major = (long)rounded;
        var scale = 1;
        for (var i = 0; i < precision; i++) scale *= 10;
        var minor = (int)((rounded - major) * scale);
        if (currency == "PHP" && precision == 2)
            return Whole(major) + (major == 1 ? " Philippine peso" : " Philippine pesos") +
                " and " + Whole(minor) + (minor == 1 ? " centavo" : " centavos");
        var words = Whole(major) + " " + currency;
        return precision == 0 ? words : words + $" and {minor}/{scale}";
    }

    private static string Whole(long value)
    {
        if (value == 0) return Small[0];
        var parts = new List<string>();
        for (var place = 0; value != 0; place++, value /= 1000)
        {
            var group = (int)(value % 1000);
            if (group == 0) continue;
            var tail = group % 100;
            var words = group >= 100 ? Small[group / 100] + " hundred" : "";
            if (tail != 0)
            {
                if (words.Length != 0) words += " ";
                words += tail < 20 ? Small[tail] : Tens[tail / 10] + (tail % 10 == 0 ? "" : "-" + Small[tail % 10]);
            }
            parts.Add(words + Places[place]);
        }
        parts.Reverse();
        return string.Join(" ", parts);
    }
}
