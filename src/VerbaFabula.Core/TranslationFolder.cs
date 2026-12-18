using System.Security.Cryptography;
using System.Text;

namespace VerbaFabula.Core;

internal static class TranslationFolder
{
    internal static string Name(CampaignLanguage language)
    {
        if (!language.IsValid) throw AppMessage.Invalid("engine.language");
        if (language.Code == "und")
            return "und-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(language.Name!)));

        return language.Code is "con" or "prn" or "aux" or "nul" ? "_" + language.Code : language.Code;
    }
}
