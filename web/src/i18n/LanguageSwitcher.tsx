import { LOCALES, type Locale } from './types'
import { useLocale } from './LocaleContext'

/** Compact RU | EN control for map chrome and status header. */
export function LanguageSwitcher() {
  const { locale, setLocale, t } = useLocale()

  return (
    <span className="source-switcher lang-switcher" role="group" aria-label={t('lang.switcher')}>
      {LOCALES.map((code) => (
        <button
          key={code}
          type="button"
          className={locale === code ? 'city-switcher-btn is-selected' : 'city-switcher-btn'}
          aria-pressed={locale === code}
          onClick={() => setLocale(code as Locale)}
        >
          {t(code === 'ru' ? 'lang.ru' : 'lang.en')}
        </button>
      ))}
    </span>
  )
}
