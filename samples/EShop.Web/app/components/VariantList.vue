<script setup lang="ts">
const { product } = defineProps<{ product: Product }>()
const emit = defineEmits<{ changed: [] }>()

const { run, running } = useAction()

const received = reactive<Record<string, number>>({})
async function receive(sku: string) {
  const quantity = received[sku] ?? 10
  if (await run(`${quantity} × ${sku} received`, () =>
    $eshop('/api/products/{id}/stock', { method: 'POST', path: { id: product.id }, body: { sku, quantity } }))) emit('changed')
}

const variant = reactive({ sku: '', name: '', price: 1 })
async function add() {
  if (!await run('Added', () =>
    $eshop('/api/products/{id}/variants', { method: 'POST', path: { id: product.id }, body: { ...variant } }))) return
  Object.assign(variant, { sku: '', name: '', price: 1 })
  emit('changed')
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <form
      v-for="item in product.variants"
      :key="item.sku"
      class="flex flex-wrap items-center gap-3"
      @submit.prevent="receive(item.sku)"
    >
      <span class="flex-1">{{ item.name }} <span class="text-sm text-muted">{{ item.sku }}</span></span>
      <span>{{ formatMoney(item.price) }}</span>
      <span class="w-24 text-right">{{ item.inStock }} in stock</span>
      <UInputNumber
        :model-value="received[item.sku] ?? 10"
        :min="1"
        :max="999"
        size="sm"
        class="w-28"
        :aria-label="`How many ${item.sku} came in`"
        @update:model-value="received[item.sku] = $event ?? 1"
      />
      <UButton
        type="submit"
        label="Receive"
        size="sm"
        variant="subtle"
        :disabled="running"
      />
    </form>
    <form
      class="flex flex-wrap items-center gap-3"
      @submit.prevent="add"
    >
      <UInput
        v-model="variant.name"
        placeholder="New variant"
        aria-label="Name of the new variant"
        size="sm"
        class="flex-1"
      />
      <UInput
        v-model="variant.sku"
        placeholder="SKU"
        aria-label="SKU"
        size="sm"
      />
      <UInputNumber
        v-model="variant.price"
        :min="0"
        :step="0.01"
        size="sm"
        class="w-28"
        aria-label="Price"
      />
      <UButton
        type="submit"
        label="Add variant"
        size="sm"
        color="neutral"
        variant="subtle"
        :disabled="running"
      />
    </form>
  </div>
</template>
