// Flags as GET /flags/{id} serves them (docs/STATUS.md, F01).

export const judge = (changes = {}) => ({
  duration: 50,
  position: 28.5,
  cuts: [
    { start: 27.4, end: 28.4, phrase: 'damn', phrases: ['damn'], source: 'player' },
    { start: 29.51, end: 30.51, phrase: 'hell', phrases: ['hell'], source: 'server' },
    { start: 40, end: 41, phrase: 'damn', phrases: ['damn'], source: 'server' },
  ],
  region: [23.5, 30.51],
  limits: [3, 47],
  words: [
    { text: ' oh', start: 27.2, end: 27.5 },
    { text: ' Damn,', start: 27.62, end: 28.11 },
  ],
  coverage: [[0, 50]],
  ...changes,
});

export const flag = (changes = {}) => ({
  schema_version: 1,
  id: '20261225-115713-85cc3011',
  request_id: 'r1',
  created_at: '2026-12-25T11:57:13+00:00',
  kind: 'bad_cut',
  position: 50.5,
  note: '',
  video: {
    provider: 'youtube',
    video_id: 'jNQXAC9IVRw',
    watch_url: 'https://www.youtube.com/watch?v=jNQXAC9IVRw',
    clip_url: 'https://www.youtube.com/watch?v=jNQXAC9IVRw&t=22s',
    title: 'A talk',
    channel: 'Someone',
    duration: 90,
  },
  clip: { status: 'captured', error: null, start: 22, end: 72, codec: 'opus', format_id: '251' },
  player_cuts: { session: 's', revision: 4, cuts: [{ start: 49.4, end: 50.4, phrase: 'damn' }] },
  analysis: null,
  configuration: { model: 'large-v3-turbo' },
  player: { method: 'silence', gate_reason: 'covered' },
  review: null,
  judge: judge(),
  ...changes,
});

export const summary = (f) => ({
  id: f.id,
  created_at: f.created_at,
  kind: f.kind,
  position: f.position,
  note: f.note,
  category: f.category ?? null,
  provider: f.video.provider,
  video_id: f.video.video_id,
  title: f.video.title,
  channel: f.video.channel,
  clip_status: f.clip.status,
  clip_error: f.clip.error,
  reviewed: f.review !== null,
  outcome: f.review?.outcome ?? null,
  reviewed_at: f.review?.reviewed_at ?? null,
});

/** What the server stores for a review, near enough. */
export const stored = (body, onList = () => true) => ({
  outcome: body.outcome,
  reviewed_at: '2026-12-25T12:00:00+00:00',
  region: body.region ?? null,
  cuts: (body.cuts ?? []).map((cut) => ({ ...cut, phrase: 'x' })),
  swears: (body.swears ?? []).map((swear) => ({
    ...swear,
    on_list: onList(swear.phrase),
    list_phrase: onList(swear.phrase) ? swear.phrase : null,
  })),
});
