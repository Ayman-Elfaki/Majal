<script setup lang="ts">
import type { TableColumn } from '@nuxt/ui'

const { cursor } = useCursor()
const { data: receipts, status } = await useEshopData('/api/receipts', { query: computed(() => ({ size: 10, ...cursor.value })) })

const columns: TableColumn<Receipt>[] = [
  { accessorKey: 'at', header: 'At (UTC)' },
  { accessorKey: 'amount', header: 'Amount' },
  { accessorKey: 'order', header: '' }
]
</script>

<template>
  <div class="flex flex-col gap-6">
    <PageTitle
      title="Receipts"
      description="Billing writes one when Sales says that an order was paid."
    />

    <UTable
      :data="receipts?.items ?? []"
      :columns="columns"
      :loading="status === 'pending'"
      empty="No receipts"
    >
      <template #at-cell="{ row }">
        {{ formatTime(row.original.at) }}
      </template>
      <template #amount-cell="{ row }">
        {{ formatMoney(row.original.amount) }}
      </template>
      <template #order-cell="{ row }">
        <ULink :to="`/orders/${row.original.order}`">
          Order
        </ULink>
      </template>
    </UTable>

    <PageButtons
      v-model="cursor"
      :page="receipts"
    />
  </div>
</template>
