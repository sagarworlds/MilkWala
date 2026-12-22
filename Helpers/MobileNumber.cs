namespace MilkWala.Helpers
{
    /// <summary>Normalises Indian mobile numbers so "+91 98765-43210" and "9876543210" compare equal.</summary>
    public static class MobileNumber
    {
        private const int SubscriberDigits = 10;

        /// <summary>
        /// Keeps ASCII digits only and accepts a 10-digit Indian mobile number, optionally prefixed by
        /// <c>0</c>, <c>91</c>, or <c>0091</c>. Returns an empty string for null, blank, non-ASCII, or
        /// invalid-length input so callers can treat it as "no number".
        /// </summary>
        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var digits = new string(value.Where(char.IsAsciiDigit).ToArray());
            if (digits.Length == SubscriberDigits)
                return digits;
            if (digits.Length == SubscriberDigits + 1 && digits.StartsWith('0'))
                return digits[1..];
            if (digits.Length == SubscriberDigits + 2 && digits.StartsWith("91", StringComparison.Ordinal))
                return digits[2..];
            if (digits.Length == SubscriberDigits + 4 && digits.StartsWith("0091", StringComparison.Ordinal))
                return digits[4..];

            return string.Empty;
        }
    }
}
