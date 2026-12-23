<script setup lang="ts">
const id = useRoute().params.id as string
const { role } = useDemoUser()
const { run, running } = useAction()

const [{ data: order, refresh: refreshOrder }, { data: checkout, refresh: refreshCheckout }] = await Promise.all([
  useEshopData('/api/orders/{id}', { path: { id } }),
  useEshopData('/api/orders/{id}/checkout', { path: { id } })
])

const refresh = () => Promise.all([refreshOrder(), refreshCheckout()])
const total = computed(() => order.value?.lines?.reduce((sum, line) => sum + line.price * line.quantity, 0) ?? 0)

// The API talks to the payment gateway in the background, so we look again until it has the answer.
const isWorking = computed(() => ['capturing', 'releasing'].includes(checkout.value?.state ?? ''))
let timer: ReturnType<typeof setInterval> | undefined
onMounted(() => {
  timer = setInterval(() => {
    if (isWorking.value) refresh()
  }, 500)
})
onUnmounted(() => clearInterval(timer))

async function act(title: string, request: () => Promise<unknown>) {
  await run(title, request)
  // Also after a refusal: it often means that somebody else was faster.
  await refresh()
}

const payOnline = () => act('Payment started', () =>
  $eshop('/api/orders/{id}/checkout', { method: 'POST', path: { id }, body: { payment: crypto.randomUUID() } }))

const payAtDesk = () => act('Paid', () =>
  $eshop('/api/orders/{id}/pay', { method: 'POST', path: { id }, body: { payment: crypto.randomUUID(), amount: total.value } }))

const reason = ref('')
const cancel = () => act('Cancelled', () =>
  $eshop('/api/orders/{id}/cancel', { method: 'POST', path: { id }, body: { reason: reason.value || null } }))
</script>

<template>
  <div class="flex flex-col gap-6">
    <UEmpty
      v-if="!order"
      icon="i-lucide-search-x"
      title="There is no such order"
      :actions="[{ label: 'All orders', to: '/orders' }]"
    />

    <template v-else>
      <PageTitle
        title="Order"
        :description="`Placed ${formatTime(order.placedAt)} UTC, to ${order.address.street}, ${order.address.city}`"
      >
        <UBadge
          v-bind="stateBadge(order.state)"
          size="lg"
          variant="subtle"
        />
      </PageTitle>

      <div class="grid gap-6 lg:grid-cols-3">
        <UCard class="self-start lg:col-span-2">
          <template #header>
            <h2 class="font-semibold">
              Lines
            </h2>
          </template>
          <p v-if="order.reason">
            {{ order.reason }}
          </p>
          <ul
            v-else
            class="divide-y divide-default"
          >
            <li
              v-for="line in order.lines"
              :key="line.sku"
              class="flex justify-between py-2"
            >
              <span>{{ line.quantity }} × {{ line.name }}</span>
              <span>{{ formatMoney(line.price * line.quantity) }}</span>
            </li>
            <li class="flex justify-between py-2 font-semibold">
              <span>Total</span>
              <span>{{ formatMoney(total) }}</span>
            </li>
          </ul>
        </UCard>

        <UCard
          v-if="checkout"
          class="self-start"
        >
          <template #header>
            <div class="flex items-center justify-between">
              <h2 class="font-semibold">
                Payment
              </h2>
              <UBadge
                v-bind="stateBadge(checkout.state)"
                variant="subtle"
              />
            </div>
          </template>

          <div class="flex flex-col gap-4">
            <p v-if="order.payment">
              {{ formatMoney(order.payment.amount) }} on {{ formatTime(order.payment.at) }} UTC
            </p>
            <template v-if="order.state === 'open'">
              <p class="text-sm text-muted">
                It is cancelled when it is not paid by {{ formatTime(checkout.payBy) }} UTC.
              </p>
              <UButton
                v-if="role === 'cashier'"
                :label="`Take ${formatMoney(total)}`"
                icon="i-lucide-banknote"
                block
                :loading="running"
                @click="payAtDesk"
              />
              <UButton
                v-else
                label="Pay online"
                icon="i-lucide-credit-card"
                block
                :loading="running || isWorking"
                @click="payOnline"
              />
              <UInput
                v-model="reason"
                placeholder="Why cancel it?"
                aria-label="Reason"
              />
              <UButton
                label="Cancel the order"
                color="error"
                variant="subtle"
                block
                :disabled="running"
                @click="cancel"
              />
            </template>
          </div>
        </UCard>
      </div>
    </template>
  </div>
</template>
