import type { components } from '#nuxt-api-party/eshop'

type Schemas = components['schemas']

export type Product = Schemas['ProductView']
export type Variant = Schemas['VariantView']
export type DiscontinuedProduct = Schemas['ListDiscontinuedProductsItem']
export type StockMovement = Schemas['ListMovementsItem']
export type OrderItem = Schemas['ListOrdersItem']
export type Receipt = Schemas['ListReceiptsItem']
export type EshopProblem = Schemas['ProblemDetails']

export const formatMoney = (amount: number) => new Intl.NumberFormat('en', { style: 'currency', currency: 'USD' }).format(amount)

// One time zone, or the server and the browser would not agree on the text.
export const formatTime = (at: string) =>
  new Intl.DateTimeFormat('en', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' }).format(new Date(at))

const colors: Record<string, 'info' | 'success' | 'warning'> = {
  open: 'info',
  awaiting_payment: 'info',
  paid: 'success',
  capturing: 'warning',
  releasing: 'warning'
}

/** `awaiting_payment` as a badge: the names of states are the API's. */
export const stateBadge = (state: string) => ({ label: state.replace('_', ' '), color: colors[state] ?? 'neutral' as const })
