<script setup lang="ts">
const { run, running } = useAction()
const { cursor } = useCursor()
const { data: products, refresh } = await useEshopData('/api/products', { query: computed(() => ({ size: 10, ...cursor.value })) })

async function act(title: string, request: () => Promise<unknown>) {
  const isDone = await run(title, request)
  if (isDone) await refresh()
  return isDone
}

const name = ref('')
async function add() {
  if (await act('Added', () => $eshop('/api/products', { method: 'POST', body: { name: name.value } }))) name.value = ''
}

const discontinue = (product: Product) => act(`${product.name} is not sold any more`, () =>
  $eshop('/api/products/{id}', { method: 'DELETE', path: { id: product.id } }))
</script>

<template>
  <div class="flex flex-col gap-6">
    <PageTitle
      title="Products"
      description="Each comes in one or more variants, which have the price and the stock."
    >
      <form
        class="flex gap-2"
        @submit.prevent="add"
      >
        <UInput
          v-model="name"
          placeholder="New product"
          aria-label="Name of the new product"
        />
        <UButton
          type="submit"
          label="Add"
          icon="i-lucide-plus"
          :loading="running"
        />
      </form>
    </PageTitle>

    <UCard
      v-for="product in products?.items"
      :key="product.id"
    >
      <template #header>
        <div class="flex items-center justify-between">
          <h2 class="font-semibold">
            {{ product.name }}
          </h2>
          <div class="flex gap-2">
            <MovementsButton :product="product" />
            <UButton
              label="Discontinue"
              color="error"
              variant="ghost"
              size="sm"
              @click="discontinue(product)"
            />
          </div>
        </div>
      </template>
      <VariantList
        :product="product"
        @changed="refresh()"
      />
    </UCard>

    <PageButtons
      v-model="cursor"
      :page="products"
    />
  </div>
</template>
