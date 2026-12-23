import { describe, expect, it } from 'vitest'
import { graphqlEndpoint, signalrEndpoint } from './runtimeConfig.ts'

describe('graphql endpoint', () => {
  it('uses the relative path when the page is served by the dev server', () => {
    expect(graphqlEndpoint(undefined)).toBe('/graphql')
    expect(graphqlEndpoint({ graphqlUrl: '  ' })).toBe('/graphql')
  })

  it('uses the address written when the container starts', () => {
    expect(graphqlEndpoint({ graphqlUrl: 'http://localhost:5001/graphql' })).toBe(
      'http://localhost:5001/graphql',
    )
  })
})

describe('signalr endpoint', () => {
  it('uses the relative hub path when the page is served by the dev server', () => {
    expect(signalrEndpoint(undefined)).toBe('/hubs/readings')
    expect(signalrEndpoint({ signalrUrl: '  ' })).toBe('/hubs/readings')
  })

  it('uses the address written when the container starts', () => {
    expect(signalrEndpoint({ signalrUrl: 'http://localhost:5002/hubs/readings' })).toBe(
      'http://localhost:5002/hubs/readings',
    )
  })
})
