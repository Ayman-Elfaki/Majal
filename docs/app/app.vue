<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'

const route = useRoute()
const runtimeConfig = useRuntimeConfig()

const { data: navigation } = await useAsyncData('navigation', () => queryCollectionNavigation('docs'))
const { data: files } = useLazyAsyncData('search', () => queryCollectionSearchSections('docs'), {
  server: false
})

provide('navigation', navigation)

const searchTerm = ref('')

const headerItems = computed<NavigationMenuItem[]>(() => [
  {
    label: 'Getting Started',
    to: '/getting-started',
    active: route.path.startsWith('/getting-started')
  },
  {
    label: 'Domain Modeling',
    to: '/domain-modeling/entities',
    active: route.path.startsWith('/domain-modeling') || route.path.startsWith('/entity-traits')
  },
  {
    label: 'Integrations',
    to: '/integrations/ef-core',
    active: route.path.startsWith('/integrations')
  },
  {
    label: 'Tutorials',
    to: '/tutorials',
    active: route.path.startsWith('/tutorials')
  },
  {
    label: 'Reference',
    to: '/reference/attributes',
    active: route.path.startsWith('/reference')
  }
])

const llmsTxtUrl = computed(() => `${runtimeConfig.app.baseURL}llms.txt`)
const llmsFullUrl = computed(() => `${runtimeConfig.app.baseURL}llms-full.txt`)
</script>

<template>
  <UApp>
    <UHeader to="/">
      <template #title>
        <AppLogo />
      </template>

      <UNavigationMenu
        :items="headerItems"
        variant="link"
      />

      <template #right>
        <UContentSearchButton />
        <UColorModeButton />
        <UButton
          icon="i-lucide-package"
          color="neutral"
          variant="ghost"
          to="https://www.nuget.org/packages/Majal/"
          target="_blank"
          aria-label="Majal on NuGet"
        />
        <UButton
          icon="i-simple-icons-github"
          color="neutral"
          variant="ghost"
          to="https://github.com/Ayman-Elfaki/Majal"
          target="_blank"
          aria-label="Majal on GitHub"
        />
      </template>

      <template #body>
        <UNavigationMenu
          :items="headerItems"
          orientation="vertical"
          class="-mx-2.5 mb-4"
        />
        <USeparator class="mb-4" />
        <UContentNavigation
          v-if="navigation"
          :navigation="navigation"
          highlight
        />
      </template>
    </UHeader>

    <UMain>
      <NuxtLayout>
        <NuxtPage />
      </NuxtLayout>
    </UMain>

    <UFooter>
      <template #left>
        <p class="text-sm text-muted">
          Majal — MIT License © {{ new Date().getFullYear() }} Ayman Elfaki
        </p>
      </template>

      <template #right>
        <UButton
          label="llms.txt"
          color="neutral"
          variant="ghost"
          size="sm"
          icon="i-lucide-sparkles"
          :to="llmsTxtUrl"
          external
          target="_blank"
        />
        <UButton
          label="llms-full.txt"
          color="neutral"
          variant="ghost"
          size="sm"
          icon="i-lucide-file-text"
          :to="llmsFullUrl"
          external
          target="_blank"
        />
        <UButton
          icon="i-lucide-package"
          color="neutral"
          variant="ghost"
          size="sm"
          to="https://www.nuget.org/packages/Majal/"
          target="_blank"
          aria-label="NuGet"
        />
        <UButton
          icon="i-simple-icons-github"
          color="neutral"
          variant="ghost"
          size="sm"
          to="https://github.com/Ayman-Elfaki/Majal"
          target="_blank"
          aria-label="GitHub"
        />
      </template>
    </UFooter>

    <ClientOnly>
      <LazyUContentSearch
        v-model:search-term="searchTerm"
        :files="files"
        :navigation="navigation"
        :fuse="{ resultLimit: 42 }"
      />
    </ClientOnly>
  </UApp>
</template>
