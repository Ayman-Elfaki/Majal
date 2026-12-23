export const demoRoles = ['guest', 'customer', 'cashier', 'manager'] as const

export type DemoRole = typeof demoRoles[number]

/** Who is using the shop. There is no sign-in in this sample: you are who you say you are. */
export const useDemoUser = () => useNuxtApp().$demoUser
