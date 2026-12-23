<script setup lang="ts">
/** Goes through a list that the API pages with cursors: `start` and `end` are null where it ends. */
defineProps<{ page?: { start: string | null, end: string | null } }>()

const cursor = defineModel<{ after?: string, before?: string }>({ required: true })
</script>

<template>
  <div
    v-if="page && (page.start || page.end)"
    class="flex justify-center gap-2"
  >
    <UButton
      label="Previous"
      icon="i-lucide-chevron-left"
      color="neutral"
      variant="subtle"
      :disabled="!page.start"
      @click="cursor = { before: page.start! }"
    />
    <UButton
      label="Next"
      trailing-icon="i-lucide-chevron-right"
      color="neutral"
      variant="subtle"
      :disabled="!page.end"
      @click="cursor = { after: page.end! }"
    />
  </div>
</template>
