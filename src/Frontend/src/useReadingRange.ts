import { gql } from '@apollo/client'
import { useQuery } from '@apollo/client/react'
import { useState } from 'react'
import { utcDayRange, type UtcRange } from './chartSeries.ts'

const NewestReadingQuery = gql`
  query NewestReading {
    readings(first: 1, order: [{ ingestedAt: DESC }]) {
      nodes {
        ingestedAt
      }
    }
  }
`

type NewestReadingData = {
  readings: {
    nodes: { ingestedAt: string }[]
  }
}

export type ReadingInterval = {
  range: UtcRange | null
  waiting: boolean
  error?: { message: string }
  newestEmpty: boolean
  setRange: (range: UtcRange) => void
}

export function useReadingRange(): ReadingInterval {
  const newest = useQuery<NewestReadingData>(NewestReadingQuery, {
    notifyOnNetworkStatusChange: false,
  })
  const [override, setRange] = useState<UtcRange | null>(null)
  const ingestedAt = newest.data?.readings.nodes[0]?.ingestedAt

  return {
    range: override ?? (ingestedAt ? utcDayRange(ingestedAt) : null),
    waiting: newest.loading && newest.data === undefined,
    error: newest.data === undefined ? newest.error : undefined,
    newestEmpty: newest.data !== undefined && newest.data.readings.nodes.length === 0,
    setRange,
  }
}
