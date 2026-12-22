import type { FieldValues, Path, UseFormSetError } from 'react-hook-form'
import type { ApiError } from '@/api/client'

/** Puts the server's field errors on the matching inputs. Returns what could not be placed. */
export function placeErrors<T extends FieldValues>(error: ApiError, setError: UseFormSetError<T>, known: string[]): string {
  const rest: string[] = []
  for (const [key, messages] of Object.entries(error.errors)) {
    const path = key.replace(/\[(\d+)\]/g, '.$1')
    if (known.includes(path.split('.')[0]!)) setError(path as Path<T>, { type: 'server', message: messages[0] })
    else rest.push(...messages)
  }
  return rest.join(' ') || (Object.keys(error.errors).length === 0 ? error.message : '')
}
