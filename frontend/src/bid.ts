export function limitError(value: string, next: number, step: number, available: number) {
  if (value === '') return ''
  const amount = Number(value)
  if (!Number.isSafeInteger(amount) || amount < next) return 'Choose at least ' + next + ' points.'
  if (amount > available) return 'Your available maximum is ' + available + ' points.'
  if ((amount - next) % step !== 0) return 'Use increments of ' + step + ' starting at ' + next + '.'
  return ''
}

export function bidKey(lot: string, price: number, limit: string) {
  return [lot, price, limit].join(':')
}
