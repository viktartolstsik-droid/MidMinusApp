export type AppConfig = {
  graphqlUrl?: string
  signalrUrl?: string
}

export function graphqlEndpoint(config: AppConfig | undefined): string {
  const value = config?.graphqlUrl?.trim()
  if (!value) {
    return '/graphql'
  }

  return value
}

export function signalrEndpoint(config: AppConfig | undefined): string {
  const value = config?.signalrUrl?.trim()
  if (!value) {
    return '/hubs/readings'
  }

  return value
}

declare global {
  interface Window {
    __APP_CONFIG__?: AppConfig
  }
}
