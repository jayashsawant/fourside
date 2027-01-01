import { useEffect, useState } from 'react'
import { HubConnectionBuilder } from '@microsoft/signalr'
import { cache, origin } from './api'

export type Stage = 'League' | 'SemiFinal' | 'Final' | 'QuarterFinal' | `RoundOf${number}`
export function roundTitle(stage: Stage) {
  switch (stage) {
    case 'League': return 'League'
    case 'SemiFinal': return 'Semi-finals'
    case 'QuarterFinal': return 'Quarter-finals'
    case 'Final': return 'Final'
    default: return 'Round of ' + stage.slice(7)
  }
}
export function groupName(number: number) {
  let label = ''
  for (let i = number; i > 0; i = Math.floor((i - 1) / 26)) {
    label = String.fromCharCode(65 + (i - 1) % 26) + label
  }
  return 'Group ' + label
}
export function stageName(game: { stage: Stage; round: number; groupNumber?: number | null }) {
  if (game.groupNumber) return groupName(game.groupNumber) + ' / Round ' + game.round
  if (game.stage === 'QuarterFinal') return 'Quarter-final ' + game.round
  if (game.stage.startsWith('RoundOf')) return roundTitle(game.stage) + ' / Match ' + game.round
  return game.stage === 'Final'
    ? 'Final'
    : game.stage === 'SemiFinal'
      ? 'Semi-final ' + game.round
      : 'Round ' + game.round
}
export type Side = { id: string; name: string }
export type PlayType = 'Goal' | 'YellowCard' | 'RedCard'
export type MatchLog = {
  id: string
  action: PlayType | 'Start' | 'Pause' | 'Resume' | 'Finish' | 'Reopen'
  teamId: string | null
  playerId: string | null
  playerName: string | null
  playerNumber: number | null
  assistId: string | null
  assistName: string | null
  elapsedMs: number
  outUntilMs: number | null
  voided: boolean
  replacesId: string | null
}
export interface Board {
  groupNumber: number | null
  stage: Stage
  round: number
  homePenalties: number | null
  awayPenalties: number | null
  walkoverWinner: string | null
  awardId: string | null
  awardName: string | null
  locked: boolean
  id: string
  version: string
  home: Side
  away: Side
  venue: string
  kickoff: string
  durationMinutes: number
  status: 'Scheduled' | 'Live' | 'Paused' | 'Finished'
  elapsedMs: number
  homeGoals: number
  awayGoals: number
  events: MatchLog[]
}

export const scorePath = '/api/public/scores/'
export function updateScores(id?: string) {
  return cache.invalidateQueries({
    predicate: (q) => {
      const url = String(q.queryKey[0])
      return (
        url === '/api/public/standings' || url === '/api/public/statistics' ||
        url.startsWith('/api/public/fixtures') ||
        url.startsWith(scorePath + (id ?? ''))
      )
    },
  })
}

// Each notification refetches the server's canonical state, including corrections.
export function useScoreUpdates() {
  const [connected, setConnected] = useState(false)
  useEffect(() => {
    const hub = new HubConnectionBuilder()
      .withUrl(origin + '/live-scores', { withCredentials: false })
      .withAutomaticReconnect()
      .build()
    let active = true
    function online() {
      if (active) {
        setConnected(true)
        void updateScores()
      }
    }
    function offline() {
      if (active) setConnected(false)
    }
    let timer: number | undefined
    hub.on('ScoreChanged', () => {
      if (timer !== undefined) return
      timer = window.setTimeout(() => {
        timer = undefined
        if (active) void updateScores()
      }, 60 + Math.random() * 420)
    })
    hub.onreconnected(online)
    hub.onreconnecting(offline)
    hub.onclose(offline)
    hub.start().then(online).catch(offline)
    return () => {
      window.clearTimeout(timer)
      active = false
      void hub.stop()
    }
  }, [])
  return connected
}
