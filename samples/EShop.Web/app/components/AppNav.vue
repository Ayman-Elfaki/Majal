<script setup lang="ts">
const { role } = useDemoUser()

// The API decides what everybody may do. This only leaves out what would be refused.
const items = computed(() => [
  { label: 'Shop', to: '/', icon: 'i-lucide-store' },
  ...(role.value === 'guest'
    ? []
    : [
        { label: 'Orders', to: '/orders', icon: 'i-lucide-shopping-cart' },
        { label: 'Receipts', to: '/receipts', icon: 'i-lucide-receipt' }
      ]),
  ...(role.value === 'manager'
    ? [
        { label: 'Products', to: '/products', icon: 'i-lucide-package' },
        { label: 'Discontinued', to: '/products/discontinued', icon: 'i-lucide-archive' }
      ]
    : [])
])
</script>

<template>
  <UNavigationMenu :items="items" />
</template>
