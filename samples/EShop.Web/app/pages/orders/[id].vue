<script setup lang="ts">
import {
  orderStatusColors,
  type ChangeOrderStatusRequest,
  type GetOrderResponse,
  type OrderStatus
} from '~/types/eshop'

const route = useRoute()
const orderId = route.params.id as string

const { data, refresh, status } = await useEshopData<GetOrderResponse>(`orders/${orderId}`)
const toast = useToast()

// `lineIds` and `order.lines` come from the same underlying collection in the same iteration order (see
// GetOrderQuery.cs), so zipping them by index recovers each line's ID for the reorder control below.
const lineRows = computed(() => {
  if (!data.value) return []
  return data.value.order.lines.map((line, i) => ({
    id: data.value!.lineIds[i]!,
    ...line
  }))
})

const total = computed(() =>
  lineRows.value.reduce((sum, l) => sum + l.unitPrice.amount * l.quantity, 0)
)

// The buttons come from `nextStates`, which the API reads from the generated OrderStatusTransitions, so the page
// never offers a move the state machine refuses. `version` is the one this page loaded: if someone else changed the
// order meanwhile, the API answers 409 and the page reloads instead of overwriting their change.
const note = ref('')
const changing = ref<OrderStatus | null>(null)

async function changeStatus(target: OrderStatus) {
  if (!data.value) return

  changing.value = target
  try {
    const body: ChangeOrderStatusRequest = {
      status: target,
      version: data.value.version,
      note: note.value.trim() || null
    }
    await $eshop(`orders/${orderId}/status`, { method: 'POST', body })
    toast.add({ title: `Order marked ${target.toLowerCase()}`, color: 'success' })
    note.value = ''
  } catch (error) {
    const response = (error as { response?: { status?: number, _data?: { title?: string } } }).response
    toast.add(response?.status === 409
      ? { title: 'Someone else changed this order', description: 'It has been reloaded; try again.', color: 'warning' }
      : { title: 'Could not change the status', description: response?._data?.title ?? String(error), color: 'error' })
  } finally {
    changing.value = null
    await refresh()
  }
}

async function move(index: number, direction: -1 | 1) {
  const targetIndex = index + direction
  if (targetIndex < 0 || targetIndex >= lineRows.value.length) return

  const ids = lineRows.value.map(l => l.id)
  ;[ids[index], ids[targetIndex]] = [ids[targetIndex]!, ids[index]!]

  await $eshop(`orders/${orderId}/lines/reorder`, {
    method: 'PATCH',
    body: { lineIdsInOrder: ids }
  })
  toast.add({ title: 'Order lines reordered', color: 'success' })
  await refresh()
}
</script>

<template>
  <div class="flex flex-col gap-6">
    <div class="flex items-center gap-3">
      <UButton
        to="/orders"
        icon="i-lucide-arrow-left"
        color="neutral"
        variant="ghost"
        square
      />
      <h1 class="text-2xl font-bold">
        Order {{ orderId }}
      </h1>
    </div>

    <USkeleton
      v-if="status === 'pending'"
      class="h-48 w-full"
    />

    <template v-else-if="data">
      <UCard>
        <template #header>
          <div class="flex items-center justify-between">
            <span class="font-semibold">Status</span>
            <span class="text-sm text-muted">version {{ data.version }}</span>
          </div>
        </template>
        <div class="flex flex-col gap-4">
          <UBadge
            :label="data.status"
            :color="orderStatusColors[data.status]"
            size="lg"
            variant="subtle"
            class="self-start"
          />
          <div
            v-if="data.nextStates.length"
            class="flex flex-wrap items-end gap-2"
          >
            <UFormField
              label="Note"
              class="min-w-64 flex-1"
            >
              <UInput
                v-model="note"
                class="w-full"
                placeholder="Optional, e.g. a tracking number or reason"
              />
            </UFormField>
            <UButton
              v-for="next in data.nextStates"
              :key="next"
              :label="`Mark ${next.toLowerCase()}`"
              :color="next === 'Canceled' ? 'error' : 'primary'"
              :variant="next === 'Canceled' ? 'soft' : 'solid'"
              :loading="changing === next"
              :disabled="changing !== null"
              @click="changeStatus(next)"
            />
          </div>
          <p
            v-else
            class="text-sm text-muted"
          >
            {{ data.status }} is final: no further changes.
          </p>
        </div>
      </UCard>

      <UCard>
        <template #header>
          <span class="font-semibold">Timeline</span>
        </template>
        <ol class="flex flex-col gap-3">
          <li
            v-for="(entry, i) in data.timeline"
            :key="i"
            class="flex gap-3"
          >
            <UIcon
              name="i-lucide-circle-dot"
              class="mt-1 shrink-0 text-primary"
            />
            <div>
              <p class="font-medium capitalize">
                {{ entry.event }}
              </p>
              <p class="text-sm text-muted">
                {{ new Date(entry.at).toLocaleString() }}<template v-if="entry.actor">
                  by {{ entry.actor }}
                </template>
              </p>
              <p
                v-if="entry.note"
                class="text-sm"
              >
                {{ entry.note }}
              </p>
            </div>
          </li>
        </ol>
      </UCard>

      <UCard>
        <template #header>
          <span class="font-semibold">Customer</span>
        </template>
        {{ data.order.customerId }}
      </UCard>

      <UCard>
        <template #header>
          <span class="font-semibold">Payment method</span>
        </template>
        <template v-if="data.order.paymentMethod.$type === 'creditCardPayment'">
          Credit card ending in {{ data.order.paymentMethod.last4Digits }} ({{ data.order.paymentMethod.cardholderName }})
        </template>
        <template v-else>
          PayPal ({{ data.order.paymentMethod.payerEmail }})
        </template>
      </UCard>

      <UCard>
        <template #header>
          <span class="font-semibold">Lines</span>
        </template>
        <div class="flex flex-col divide-y divide-default">
          <div
            v-for="(line, i) in lineRows"
            :key="line.id"
            class="flex items-center justify-between py-2"
          >
            <div>
              <span class="font-medium">Product #{{ line.productId }}</span>
              <span class="text-muted"> x{{ line.quantity }} @ {{ line.unitPrice.amount }} {{ line.unitPrice.currency }}</span>
            </div>
            <div class="flex items-center gap-1">
              <UButton
                icon="i-lucide-arrow-up"
                color="neutral"
                variant="ghost"
                size="xs"
                @click="move(i, -1)"
              />
              <UButton
                icon="i-lucide-arrow-down"
                color="neutral"
                variant="ghost"
                size="xs"
                @click="move(i, 1)"
              />
            </div>
          </div>
        </div>
        <template #footer>
          <p class="text-right font-semibold">
            Total: {{ total.toFixed(2) }}
          </p>
        </template>
      </UCard>
    </template>

    <UAlert
      v-else
      icon="i-lucide-triangle-alert"
      color="error"
      title="Order not found"
    />
  </div>
</template>
