import { HubConnectionBuilder, type HubConnection } from '@microsoft/signalr'
import { useEffect, useRef, useState } from 'react'
import { liveLocation, type LiveStatus } from './liveChannel.ts'
import { signalrEndpoint } from './runtimeConfig.ts'

const retryMs = 3000

export function useLiveChannel(onReading: (location: string | null) => void): LiveStatus {
  const [status, setStatus] = useState<LiveStatus>('connecting')
  const onReadingRef = useRef(onReading)

  useEffect(() => {
    onReadingRef.current = onReading
  }, [onReading])

  useEffect(() => {
    let cancelled = false
    let retryTimer: number | undefined
    const connection: HubConnection = new HubConnectionBuilder()
      .withUrl(signalrEndpoint(window.__APP_CONFIG__))
      .withAutomaticReconnect()
      .build()

    const clearRetry = () => {
      if (retryTimer !== undefined) {
        window.clearTimeout(retryTimer)
        retryTimer = undefined
      }
    }

    const scheduleRetry = () => {
      if (cancelled || retryTimer !== undefined) {
        return
      }
      retryTimer = window.setTimeout(start, retryMs)
    }

    const start = () => {
      clearRetry()
      connection
        .start()
        .then(() => {
          if (!cancelled) {
            setStatus('live')
          }
        })
        .catch(() => {
          if (cancelled) {
            return
          }
          setStatus('offline')
          scheduleRetry()
        })
    }

    connection.on('ReadingUpdated', (payload: unknown) => {
      onReadingRef.current(liveLocation(payload))
    })
    connection.onreconnecting(() => {
      if (!cancelled) {
        setStatus('reconnecting')
      }
    })
    connection.onreconnected(() => {
      if (!cancelled) {
        setStatus('live')
        onReadingRef.current(null)
      }
    })
    connection.onclose(() => {
      if (cancelled) {
        return
      }
      setStatus('offline')
      scheduleRetry()
    })

    start()

    return () => {
      cancelled = true
      clearRetry()
      void connection.stop()
    }
  }, [])

  return status
}
