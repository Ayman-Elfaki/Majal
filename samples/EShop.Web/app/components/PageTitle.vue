<script setup lang="ts">
defineProps<{ title: string, description?: string }>()
</script>

<template>
  <div class="flex flex-wrap items-center justify-between gap-4">
    <div>
      <h1 class="text-2xl font-bold">
        {{ title }}
      </h1>
      <p
        v-if="description"
        class="text-muted"
      >
        {{ description }}
      </p>
    </div>
    <div class="flex gap-2">
      <slot />
    </div>
  </div>
</template>
