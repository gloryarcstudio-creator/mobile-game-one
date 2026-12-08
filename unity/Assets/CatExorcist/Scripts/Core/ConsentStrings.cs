// Разбор строк согласия, которые окно согласия (Google UMP) пишет в настройки устройства.
using System;
using System.Globalization;

namespace CatExorcist.Core
{
    public static class ConsentStrings
    {
        /// <summary>Рекламный партнёр вне реестра IAB в строке Google Additional Consent (ключ IABTCF_AddtlConsent):
        /// «2~согласен.согласен~dv.показан.показан». true — игрок согласился, false — партнёр был показан в окне и игрок
        /// не согласился, null — про партнёра ничего не известно (нет строки, старая версия без отказов, партнёр не в списке).
        /// Правила те же, что в адаптере Google для Unity Ads (UnityAdsAdapterUtils.hasACConsent).</summary>
        public static bool? AdditionalConsent(string ac, int providerId)
        {
            if (string.IsNullOrEmpty(ac)) return null;
            var parts = ac.Split('~');
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int version)) return null;
            string id = providerId.ToString(CultureInfo.InvariantCulture);
            if (version == 1)
                return parts.Length == 2 && Array.IndexOf(parts[1].Split('.'), id) >= 0 ? true : (bool?)null;
            if (version < 2 || parts.Length < 3) return null;
            var disclosed = parts[2].Split('.');
            if (disclosed[0] != "dv") return null;
            if (Array.IndexOf(parts[1].Split('.'), id) >= 0) return true;
            if (Array.IndexOf(disclosed, id, 1) >= 0) return false;
            return null;
        }
    }
}
