import { ApolloClient, HttpLink, InMemoryCache } from '@apollo/client'
import { graphqlEndpoint } from './runtimeConfig.ts'

const config = typeof window === 'undefined' ? undefined : window.__APP_CONFIG__

export const apolloClient = new ApolloClient({
  link: new HttpLink({ uri: graphqlEndpoint(config) }),
  cache: new InMemoryCache(),
})
