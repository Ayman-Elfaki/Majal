<script setup lang="ts">
import type { ContentNavigationItem } from '@nuxt/content'
import { findPageBreadcrumb } from '@nuxt/content/utils'
import { mapContentNavigation } from '@nuxt/ui/utils/content'

definePageMeta({
  layout: 'docs'
})

const route = useRoute()
const runtimeConfig = useRuntimeConfig()
const navigation = inject<Ref<ContentNavigationItem[] | null | undefined>>('navigation')

const { data: page } = await useAsyncData(`page:${route.path}`, () => {
  return queryCollection('docs').path(route.path).first()
})

if (!page.value) {
  throw createError({
    statusCode: 404,
    statusMessage: 'Page not found',
    fatal: true
  })
}

const { data: surround } = await useAsyncData(`surround:${route.path}`, () => {
  return queryCollectionItemSurroundings('docs', route.path, {
    fields: ['description']
  })
})

const breadcrumb = computed(() => {
  if (!navigation?.value || !page.value) {
    return []
  }

  const raw = findPageBreadcrumb(navigation.value, page.value.path)
  return mapContentNavigation(raw).map((item, idx) => {
    const isFolder = raw[idx]?.page === false || (raw[idx]?.children?.length && raw[idx]?.path !== page.value?.path && ['/domain-modeling', '/entity-traits', '/integrations', '/reference'].includes(raw[idx]?.path ?? ''))
    return isFolder ? { ...item, to: undefined } : item
  })
})

const editUrl = computed(() => {
  if (!page.value?.id) {
    return 'https://github.com/Ayman-Elfaki/Majal/tree/main/docs/content'
  }

  const relativePath = page.value.id.replace(/^docs\//, '')
  return `https://github.com/Ayman-Elfaki/Majal/edit/main/docs/content/${relativePath}`
})

const tocLinks = computed(() => page.value?.body?.toc?.links ?? [])

const communityLinks = computed(() => [
  {
    icon: 'i-lucide-pencil',
    label: 'Edit this page',
    to: editUrl.value,
    target: '_blank'
  },
  {
    icon: 'i-lucide-circle-dot',
    label: 'Report an issue',
    to: 'https://github.com/Ayman-Elfaki/Majal/issues/new',
    target: '_blank'
  },
  {
    icon: 'i-lucide-sparkles',
    label: 'llms.txt',
    to: `${runtimeConfig.app.baseURL}llms.txt`,
    external: true,
    target: '_blank'
  },
  {
    icon: 'i-lucide-file-text',
    label: 'llms-full.txt',
    to: `${runtimeConfig.app.baseURL}llms-full.txt`,
    external: true,
    target: '_blank'
  }
])

useSeoMeta({
  title: () => page.value?.title ?? 'Documentation',
  description: () => page.value?.description ?? 'Majal documentation and tutorials.'
})
</script>

<template>
  <UPage v-if="page">
    <UPageHeader
      :title="page.title"
      :description="page.description"
      :links="page.links"
    >
      <template
        v-if="breadcrumb.length"
        #headline
      >
        <UBreadcrumb :items="breadcrumb" />
      </template>
    </UPageHeader>

    <UPageBody>
      <ContentRenderer :value="page" />

      <USeparator
        v-if="surround?.length"
        class="my-8"
      />

      <UContentSurround :surround="surround" />
    </UPageBody>

    <template
      v-if="tocLinks.length || communityLinks.length"
      #right
    >
      <UContentToc
        :links="tocLinks"
        title="On this page"
        highlight
      >
        <template #bottom>
          <div class="hidden lg:block space-y-4 mt-6">
            <USeparator
              v-if="tocLinks.length"
              type="dashed"
            />
            <UPageLinks
              title="Resources"
              :links="communityLinks"
            />
          </div>
        </template>
      </UContentToc>
    </template>
  </UPage>
</template>
