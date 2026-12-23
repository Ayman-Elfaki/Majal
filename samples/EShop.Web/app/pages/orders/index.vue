<script setup lang="ts">
import type { TableColumn } from '@nuxt/ui'

const { role } = useDemoUser()
const { cursor, first } = useCursor()

const states = ['all', 'open', 'paid', 'cancelled']
const state = ref('all')
watch(state, first)

const { data: orders, status } = await useEshopData('/api/orders', {
  query: computed(() => ({ state: state.value === 'all' ? undefined : state.value, size: 10, ...cursor.value }))
})

const columns: TableColumn<OrderItem>[] = [
  { accessorKey: 'placedAt', header: 'Placed (UTC)' },
  { accessorKey: 'city', header: 'To' },
  { accessorKey: 'state', header: 'State' },
  { id: 'open', header: '' }
]
</script>

<template>
  <div class="flex flex-col gap-6">
    <PageTitle
      title="Orders"
      :description="role === 'customer' ? 'Yours. The API leaves out those of others by itself.' : 'Of all customers.'"
    >
      <USelect
        v-model="state"
        :items="states"
        class="w-36"
        aria-label="State"
      />
    </PageTitle>

    <UTable
      :data="orders?.items ?? []"
      :columns="columns"
      :loading="status === 'pending'"
      empty="No orders"
    >
      <template #placedAt-cell="{ row }">
        {{ formatTime(row.original.placedAt) }}
      </template>
      <template #state-cell="{ row }">
        <UBadge
          v-bind="stateBadge(row.original.state)"
          variant="subtle"
        />
      </template>
      <template #open-cell="{ row }">
        <UButton
          :to="`/orders/${row.original.id}`"
          label="Open"
          size="sm"
          variant="ghost"
          trailing-icon="i-lucide-arrow-right"
        />
      </template>
    </UTable>

    <PageButtons
      v-model="cursor"
      :page="orders"
    />
  </div>
</template>
