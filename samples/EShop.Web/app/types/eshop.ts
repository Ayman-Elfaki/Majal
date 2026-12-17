/**
 * Hand-written types mirroring EShop's actual JSON shapes (see samples/EShop). EShop's Wolverine.Http
 * endpoints return `Task<IResult>`, so their OpenAPI document only describes response bodies as the opaque
 * `IResult` schema -- there's nothing useful for nuxt-api-party's OpenAPI type generation to read from the
 * response side, only requests. These types fill that gap instead of leaning on codegen.
 */

export interface Money {
  amount: number
  currency: string
}

export interface CategoryTranslation {
  description: string
  locale: string
}

/** Body for `POST /categories`. */
export interface CreateCategoryRequest {
  name: string
  translations: CategoryTranslation[]
}

export interface CategoryView {
  name: string
  translations: CategoryTranslation[]
}

export interface CreateCategoryResponse {
  id: string
  category: CategoryView
}

/** Item shape for `GET /categories`. */
export interface AdminCategoryItem {
  id: string
  category: CategoryView
}

export interface ProductTranslation {
  name: string
  description: string
  locale: string
}

/** Body for `POST /products/physical`. Price is flattened via `[DtoFlatten<Money>]`. */
export interface CreatePhysicalProductRequest {
  categoryId: string
  sku: string
  priceAmount: number
  priceCurrency: string
  tags: string[]
  translations: ProductTranslation[]
  weightKg: number
  initialStockQuantity?: number
}

/** Body for `POST /products/digital`. Price is left as a nested object (unflattened). */
export interface CreateDigitalProductRequest {
  categoryId: string
  sku: string
  price: Money
  tags: string[]
  translations: ProductTranslation[]
  downloadUrl: string
  initialStockQuantity: number
}

export interface PhysicalProductView {
  sku: string
  priceAmount: number
  priceCurrency: string
  categoryId: string
  tags: string[]
  translations?: ProductTranslation[]
  weightKg: number
  initialStockQuantity: number
}

export interface DigitalProductView {
  sku: string
  priceAmount: number
  priceCurrency: string
  categoryId: string
  tags: string[]
  translations?: ProductTranslation[]
  downloadUrl: string
  initialStockQuantity: number
}

export type ProductView = PhysicalProductView | DigitalProductView

export function isDigitalProduct(product: ProductView): product is DigitalProductView {
  return 'downloadUrl' in product
}

/** Item shape for `GET /products`. */
export interface ProductListItem {
  id: string
  product: ProductView
  createdAt?: string
  updatedAt?: string | null
  sortOrder?: number
}

/** Item shape for direct polymorphic projection `GET /admin/products/deleted`. */
export type DeletedProductItem = ProductView & {
  id: string
  deletedAt?: string | null
}

/** Item shape for `GET /admin/products/translations`. */
export interface AdminProductTranslation {
  name: string
  description: string
  locale: string
}

export interface CreateCustomerRequest {
  name: string
  email: string
}

export interface CustomerView {
  name: string
  email: string
}

export interface RegisterCustomerResponse {
  id: string
  customer: CustomerView
}

/**
 * Item shape for `GET /customers?search=` -- the `POST /customers` response plus `ordersPlaced`, which the
 * `CountCustomerOrders` domain event reaction keeps in step with the customer's orders.
 */
export type CustomerListItem = RegisterCustomerResponse & { ordersPlaced: number }

export interface OrderLineRequest {
  productId: string
  quantity: number
  amountUnitPrice: number
  currencyUnitPrice: string
}

export type PaymentMethodRequest
  = | { $type: 'creditCardPayment', cardholderName: string, last4Digits: string }
    | { $type: 'payPalPayment', payerEmail: string }

/** Body for `POST /orders`. */
export interface PlaceOrderRequest {
  customerId: string
  lines: OrderLineRequest[]
  paymentMethod: PaymentMethodRequest
}

export interface OrderLineView {
  productId: string
  quantity: number
  unitPrice: Money
}

export interface FlattenedOrderLineView {
  productId: string
  quantity: number
  unitPriceAmount: number
  unitPriceCurrency: string
}

export type PaymentMethodView
  = | { $type: 'creditCardPayment', cardholderName: string, last4Digits: string }
    | { $type: 'payPalPayment', payerEmail: string }

export interface OrderView<TLine = OrderLineView> {
  customerId: string
  lines: TLine[]
  paymentMethod: PaymentMethodView
}

/** The order's lifecycle, a Majal `[StateMachine]` enum on the API (`Orders/Entities/OrderStatus.cs`). */
export type OrderStatus = 'Placed' | 'Paid' | 'Shipped' | 'Delivered' | 'Canceled'

/** One step of an order's `[Timeline]`. */
export interface TimelineEntry {
  at: string
  event: string
  note: string | null
  actor: string | null
  /** The id of who did it, when the step was logged with an `Actor<TId>`. */
  actorId: string | null
  /** Whether the system did it rather than a person. */
  isSystem: boolean
}

/** Body for `POST /orders/{id}/status`: `version` is the one the page read, so a stale page gets a 409. */
export interface ChangeOrderStatusRequest {
  status: OrderStatus
  version: number
  note: string | null
}

export interface ChangeOrderStatusResponse {
  status: OrderStatus
  version: number
  nextStates: OrderStatus[]
}

/** Badge colors for each status, shared by the order list and the order page. */
export const orderStatusColors = {
  Placed: 'info',
  Paid: 'primary',
  Shipped: 'warning',
  Delivered: 'success',
  Canceled: 'neutral'
} as const satisfies Record<OrderStatus, string>

export interface PlaceOrderResponse {
  id: string
  order: OrderView
}

/** Response shape for `GET /orders/{id}`. */
export interface GetOrderResponse {
  id: string
  lineIds: string[]
  status: OrderStatus
  nextStates: OrderStatus[]
  version: number
  timeline: TimelineEntry[]
  order: OrderView<FlattenedOrderLineView>
}

/** Item shape for `GET /orders`, newest first. */
export interface OrderListItem {
  id: string
  createdAt: string
  status: OrderStatus
  lineIds: string[]
  order: OrderView
}
