/** Every request says who sends it, as the demo authentication of the API expects. */
export default defineNuxtPlugin({
  name: 'demo-user',
  setup() {
    const role = useCookie<DemoRole>('demo-role', { default: () => 'customer' })
    const id = useCookie('demo-user', { default: () => crypto.randomUUID() })

    return {
      provide: {
        demoUser: { role },
        apiParty: {
          // A getter, so the next request already has the role that was just chosen.
          get defaults() {
            const headers: Record<string, string> = role.value === 'guest' ? {} : { 'X-Demo-Role': role.value, 'X-Demo-User': id.value }
            return { headers }
          }
        }
      }
    }
  }
})
