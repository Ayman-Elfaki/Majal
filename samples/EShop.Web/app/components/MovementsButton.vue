<script setup lang="ts">
const { product } = defineProps<{ product: Product }>()

const open = ref(false)
const { cursor, first } = useCursor()
const { data: movements, execute } = useEshopData('/api/products/{id}/movements', {
  path: { id: product.id },
  query: computed(() => ({ size: 8, ...cursor.value })),
  immediate: false,
  watch: false
})

// From the newest again each time, which is loaded because the cursor changes.
watch(open, isOpen => isOpen && first())
watch(cursor, () => execute())
</script>

<template>
  <UModal
    v-model:open="open"
    :title="product.name"
    description="Every change of the stock, the newest first."
  >
    <UButton
      label="Movements"
      icon="i-lucide-history"
      color="neutral"
      variant="ghost"
      size="sm"
    />
    <template #body>
      <p
        v-if="!movements?.items.length"
        class="text-muted"
      >
        Nothing has come in yet.
      </p>
      <ul class="flex flex-col gap-2">
        <li
          v-for="(movement, i) in movements?.items"
          :key="i"
          class="flex justify-between gap-4"
        >
          <span>{{ formatTime(movement.at) }}</span>
          <span class="flex-1">{{ movement.kind }} {{ movement.sku }}</span>
          <span>{{ movement.change > 0 ? '+' : '' }}{{ movement.change }}</span>
          <span class="text-muted">{{ movement.inStock }} left</span>
        </li>
      </ul>
      <PageButtons
        v-model="cursor"
        class="mt-4"
        :page="movements"
      />
    </template>
  </UModal>
</template>
