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
        { name: 'description', content: 'Aggregates with one type per state, features in one file, modules and workflows for .NET 11.' },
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
    '/domain': { redirect: '/domain/aggregates' },
    '/application': { redirect: '/application/modules' },
    '/infrastructure': { redirect: '/infrastructure/ef-core' },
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
