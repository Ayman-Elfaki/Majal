<script setup lang="ts">
const { role } = useDemoUser()

async function change(next: DemoRole) {
  role.value = next
  // Everybody sees something else, so we begin again.
  await navigateTo('/')
  await refreshNuxtData()
}
</script>

<template>
  <USelect
    :model-value="role"
    :items="[...demoRoles]"
    icon="i-lucide-user"
    aria-label="Who you are"
    class="w-36"
    @update:model-value="change"
  />
</template>
