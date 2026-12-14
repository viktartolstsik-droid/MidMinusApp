import { describe, expect, it } from 'vitest'
import { graphqlEndpoint } from './runtimeConfig.ts'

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
