using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using ServerPickerX.Helpers;
using ServerPickerX.Services.Loggers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Localizations
{
    public class LocalizationService(ILoggerService _loggerService) : ILocalizationService
    {
        private IResourceProvider? _currentLocaleResource;
        private IResourceProvider? _fallbackLocaleResource;

#pragma warning disable IL2026
        public async Task SetLanguage(string language)
        {
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(language);
                Thread.CurrentThread.CurrentUICulture = new CultureInfo(language);

                EnsureFallbackDictionaryLoaded();

                if (App.Current != null)
                {
                    var mergedDictionaries = App.Current.Resources.MergedDictionaries;
                    var mergedDictionariesCopy = new List<IResourceProvider>(mergedDictionaries);

                    foreach (IResourceProvider dictionary in mergedDictionariesCopy)
                    {
                        if (dictionary.TryGetResource("LanguageCode", null, out object? codeObj) &&
                            !string.Equals(codeObj?.ToString(), "en-us", StringComparison.OrdinalIgnoreCase))
                        {
                            mergedDictionaries.Remove(dictionary);
                        }
                    }

                    Uri resourceUri = ResourceHelper.CreateResourceUriFromPath("/Locales/Locale_" + language + ".axaml");
                    ResourceInclude localeResource = new(resourceUri) { Source = resourceUri };
                    _currentLocaleResource = localeResource;

                    if (!string.Equals(language, "en-us", StringComparison.OrdinalIgnoreCase))
                    {
                        mergedDictionaries.Add(localeResource);
                    }
                }
                else
                {
                    Uri resourceUri = ResourceHelper.CreateResourceUriFromPath("/Locales/Locale_" + language + ".axaml");
                    _currentLocaleResource = new ResourceInclude(resourceUri) { Source = resourceUri };
                }

                await _loggerService.LogInfoAsync($"Successfully changed locale to {language}");
            }
            catch (Exception ex)
            {
                await _loggerService.LogErrorAsync("An error has occurred while changing locale", ex.Message);
                throw;
            }
        }

        public string GetLocaleValue(string key)
        {
            if (_currentLocaleResource != null &&
                _currentLocaleResource.TryGetResource(key, null, out object? value) &&
                value != null)
            {
                return value.ToString() ?? string.Empty;
            }

            EnsureFallbackDictionaryLoaded();
            if (_fallbackLocaleResource != null &&
                _fallbackLocaleResource.TryGetResource(key, null, out object? fallbackValue) &&
                fallbackValue != null)
            {
                return fallbackValue.ToString() ?? string.Empty;
            }

            return key;
        }

        private void EnsureFallbackDictionaryLoaded()
        {
            if (_fallbackLocaleResource != null)
            {
                return;
            }

            try
            {
                Uri fallbackUri = ResourceHelper.CreateResourceUriFromPath("/Locales/Locale_en-us.axaml");
                _fallbackLocaleResource = new ResourceInclude(fallbackUri) { Source = fallbackUri };
            }
            catch
            {
            }
        }
    }
}
