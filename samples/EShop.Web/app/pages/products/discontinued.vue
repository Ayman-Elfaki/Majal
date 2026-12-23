<script setup lang="ts">
import type { TableColumn } from '@nuxt/ui'

const { run, running } = useAction()
const { cursor } = useCursor()
const { data: products, refresh, status } = await useEshopData('/api/products/discontinued', {
  query: computed(() => ({ size: 10, ...cursor.value }))
})

const columns: TableColumn<DiscontinuedProduct>[] = [
  { accessorKey: 'name', header: 'Name' },
  { accessorKey: 'at', header: 'Since (UTC)' },
  { id: 'relist', header: '' }
]

async function relist({ id, name }: DiscontinuedProduct) {
  await run(`${name} is sold again`, () => $eshop('/api/products/{id}/relist', { method: 'POST', path: { id } }))
  await refresh()
}
</script>

<template>
  <div class="flex flex-col gap-6">
    <PageTitle
      title="Discontinued products"
      description="A hidden state: they are kept, and only this list asks for them."
    />

    <UTable
      :data="products?.items ?? []"
      :columns="columns"
      :loading="status === 'pending'"
      empty="Everything is still sold"
    >
      <template #at-cell="{ row }">
        {{ formatTime(row.original.at) }}
      </template>
      <template #relist-cell="{ row }">
        <UButton
          label="Sell again"
          size="sm"
          variant="subtle"
          :disabled="running"
          @click="relist(row.original)"
        />
      </template>
    </UTable>

    <PageButtons
      v-model="cursor"
      :page="products"
    />
  </div>
</template>
