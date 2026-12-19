import { defineContentConfig, defineCollection, z } from '@nuxt/content'

export default defineContentConfig({
  collections: {
    docs: defineCollection({
      type: 'page',
      source: '**',
      schema: z.object({
        title: z.string(),
        description: z.string().optional(),
        badge: z.string().optional(),
        links: z.array(z.object({
          label: z.string(),
          icon: z.string().optional(),
          to: z.string(),
          target: z.string().optional()
        })).optional()
      })
    })
  }
})
