<script setup lang="ts">
useHead({
  meta: [
    { name: 'viewport', content: 'width=device-width, initial-scale=1' }
  ],
  htmlAttrs: {
    lang: 'en'
  }
})

const title = 'EShop'
const description = 'A small shop on top of the EShop sample API.'

useSeoMeta({
  title,
  description,
  ogTitle: title,
  ogDescription: description
})
</script>

<template>
  <UApp>
    <UHeader>
      <template #left>
        <NuxtLink to="/">
          <AppLogo />
        </NuxtLink>
      </template>

      <AppNav />

      <template #right>
        <RoleSwitch />

        <UColorModeButton />

        <UButton
          to="https://github.com/Ayman-Elfaki/Majal"
          target="_blank"
          icon="i-simple-icons-github"
          aria-label="Majal on GitHub"
          color="neutral"
          variant="ghost"
        />
      </template>
    </UHeader>

    <UMain>
      <UContainer class="py-8">
        <NuxtPage />
      </UContainer>
    </UMain>

    <UFooter>
      <template #left>
        <p class="text-sm text-muted">
          The web application of the sample for
          <a
            href="https://github.com/Ayman-Elfaki/Majal"
            class="underline"
          >Majal</a>.
        </p>
      </template>
    </UFooter>
  </UApp>
</template>
