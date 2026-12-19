// https://nuxt.com/docs/api/configuration/nuxt-config
const baseURL = process.env.NUXT_APP_BASE_URL || '/'

export default defineNuxtConfig({
  // @nuxt/ui MUST precede @nuxt/content so Nuxt UI prose/MDC components register properly
  modules: [
    '@nuxt/eslint',
    '@nuxt/ui',
    '@nuxt/content'
  ],

  devtools: {
    enabled: true
  },

  app: {
    baseURL,
    head: {
      titleTemplate: '%s — Majal',
      htmlAttrs: {
        lang: 'en'
      },
      meta: [
        { name: 'description', content: 'C# Roslyn source generators for Domain-Driven Design (DDD) patterns in .NET.' },
        { property: 'og:site_name', content: 'Majal Documentation' },
        { property: 'og:type', content: 'website' }
      ],
      link: [
        { rel: 'icon', type: 'image/svg+xml', href: `${baseURL}favicon.svg` }
      ]
    }
  },

  css: ['~/assets/css/main.css'],

  content: {
    experimental: {
      sqliteConnector: 'native'
    },
    build: {
      markdown: {
        highlight: {
          theme: {
            default: 'github-light',
            dark: 'github-dark'
          },
          langs: [
            'csharp',
            'xml',
            'bash',
            'powershell',
            'json',
            'ini',
            'sql',
            'yaml',
            'diff'
          ]
        }
      }
    }
  },

  routeRules: {
    '/domain-modeling': { redirect: '/domain-modeling/entities' },
    '/entity-traits': { redirect: '/entity-traits/auditables' },
    '/integrations': { redirect: '/integrations/ef-core' },
    '/reference': { redirect: '/reference/attributes' }
  },

  compatibilityDate: '2026-06-30',

  nitro: {
    preset: 'github_pages',
    prerender: {
      routes: ['/'],
      crawlLinks: true
    }
  },

  eslint: {
    config: {
      stylistic: {
        commaDangle: 'never',
        braceStyle: '1tbs'
      }
    }
  },

  icon: {
    clientBundle: {
      scan: true
    }
  }
})
