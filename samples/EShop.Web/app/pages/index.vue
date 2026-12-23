<script setup lang="ts">
const { role } = useDemoUser()
const { run, running } = useAction()
const { cursor, first } = useCursor()

const search = ref('')
watch(search, first)

const { data: products, refresh, status } = await useEshopData('/api/products', {
  query: computed(() => ({ search: search.value || undefined, size: 6, ...cursor.value }))
})

interface BasketLine extends Variant { quantity: number }

const basket = ref<BasketLine[]>([])
const address = reactive({ street: '1 Main St', city: 'Khartoum' })
const total = computed(() => basket.value.reduce((sum, line) => sum + line.price * line.quantity, 0))

function add(product: Product, variant: Variant) {
  const line = basket.value.find(l => l.sku === variant.sku)
  if (line) line.quantity++
  else basket.value.push({ ...variant, name: `${product.name}, ${variant.name}`, quantity: 1 })
}

async function order() {
  let id = ''
  // Only what and how many: what it costs is up to the shop.
  const isPlaced = await run('Ordered', async () => {
    ({ id } = await $eshop('/api/orders', {
      method: 'POST',
      body: { address, lines: basket.value.map(({ sku, quantity }) => ({ sku, quantity })) }
    }))
  })
  if (isPlaced) await navigateTo(`/orders/${id}`)
  else await refresh()
}
</script>

<template>
  <div class="flex flex-col gap-6">
    <PageTitle
      title="Shop"
      description="Everybody can look around. To order something, be a customer."
    >
      <UInput
        v-model.lazy="search"
        icon="i-lucide-search"
        placeholder="Search"
        aria-label="Search products"
      />
    </PageTitle>

    <div class="grid gap-6 lg:grid-cols-3">
      <div class="flex flex-col gap-6 lg:col-span-2">
        <div class="grid gap-4 sm:grid-cols-2">
          <UCard
            v-for="product in products?.items"
            :key="product.id"
          >
            <template #header>
              <h2 class="font-semibold">
                {{ product.name }}
              </h2>
            </template>
            <ul class="flex flex-col gap-3">
              <li
                v-for="variant in product.variants"
                :key="variant.sku"
                class="flex items-center justify-between gap-2"
              >
                <div>
                  <p>{{ variant.name }}</p>
                  <p class="text-sm text-muted">
                    {{ formatMoney(variant.price) }}, {{ variant.inStock }} left
                  </p>
                </div>
                <UButton
                  v-if="role === 'customer'"
                  icon="i-lucide-plus"
                  size="sm"
                  variant="subtle"
                  :aria-label="`Add ${product.name}, ${variant.name}`"
                  :disabled="variant.inStock === 0"
                  @click="add(product, variant)"
                />
              </li>
            </ul>
          </UCard>
        </div>
        <UEmpty
          v-if="status !== 'pending' && !products?.items.length"
          icon="i-lucide-package-open"
          title="Nothing found"
        />
        <PageButtons
          v-model="cursor"
          :page="products"
        />
      </div>

      <UCard
        v-if="role === 'customer'"
        class="self-start"
      >
        <template #header>
          <h2 class="font-semibold">
            Basket
          </h2>
        </template>
        <p
          v-if="!basket.length"
          class="text-muted"
        >
          Still empty.
        </p>
        <form
          v-else
          class="flex flex-col gap-4"
          @submit.prevent="order"
        >
          <div
            v-for="(line, i) in basket"
            :key="line.sku"
            class="flex items-center gap-2"
          >
            <span class="flex-1">{{ line.name }}</span>
            <UInputNumber
              v-model="line.quantity"
              :min="1"
              :max="999"
              size="sm"
              class="w-28"
              :aria-label="`How many of ${line.name}`"
            />
            <UButton
              icon="i-lucide-x"
              size="sm"
              color="neutral"
              variant="ghost"
              :aria-label="`Remove ${line.name}`"
              @click="basket.splice(i, 1)"
            />
          </div>
          <UFormField label="Street">
            <UInput
              v-model="address.street"
              class="w-full"
            />
          </UFormField>
          <UFormField label="City">
            <UInput
              v-model="address.city"
              class="w-full"
            />
          </UFormField>
          <UButton
            type="submit"
            block
            :loading="running"
            :label="`Order for ${formatMoney(total)}`"
          />
        </form>
      </UCard>
    </div>
  </div>
</template>
