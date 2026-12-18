import type { ReactNode } from 'react'
import { useLocale } from '../i18n/LocaleContext'

type QueryStateProps = {
  isPending: boolean
  isError: boolean
  errorMessage: string | null
  isEmpty: boolean
  emptyMessage: string
  children: ReactNode
}

/**
 * Shared loading / empty / error chrome so panels never fail silently.
 */
export function QueryState({
  isPending,
  isError,
  errorMessage,
  isEmpty,
  emptyMessage,
  children,
}: QueryStateProps) {
  const { t } = useLocale()
  if (isPending) {
    return <p className="panel-state">{t('panel.loading')}</p>
  }
  if (isError) {
    return <p className="panel-state panel-state-error">{errorMessage ?? t('panel.requestFailed')}</p>
  }
  if (isEmpty) {
    return <p className="panel-state">{emptyMessage}</p>
  }
  return <>{children}</>
}
