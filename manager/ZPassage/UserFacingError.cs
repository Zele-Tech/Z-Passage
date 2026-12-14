// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
namespace ZPassage;

// Only application-authored, already localized messages may be shown verbatim.
internal sealed class UserFacingError : Exception
{
    internal UserFacingError(string message) : base(message) { }
    internal static string Describe(Exception error, string? language)
    {
        if (error is UserFacingError known) return known.Message;
        System.Diagnostics.Debug.WriteLine($"Z-Passage: {error.GetType().Name} (0x{error.HResult:X8})");
        return UiLanguage.Translate(language ?? "system", "Radnja nije uspjela.", "The operation failed.") + $" (0x{error.HResult:X8})";
    }
}
