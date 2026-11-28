import { createHash } from 'node:crypto';
import { mkdir, readFile, rename, writeFile } from 'node:fs/promises';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';

const ROLE_KEYS = ['TOP', 'JUNGLE', 'MIDDLE', 'BOTTOM', 'UTILITY'];
const QUEUE = 420;
const QUEUE_NAME = 'RANKED_SOLO_5x5';
const REALM = 'https://ddragon.leagueoflegends.com/realms/kr.json';
const PLATFORM = 'https://kr.api.riotgames.com';
const REGIONAL = 'https://asia.api.riotgames.com';
const SAMPLES_FOR_TIER = 100;
const PRIOR_GAMES = 150;
const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const RETRYABLE_CONNECTION_ERRORS = new Set(['ENOTFOUND', 'EAI_AGAIN', 'ECONNRESET', 'ETIMEDOUT',
    'UND_ERR_CONNECT_TIMEOUT', 'UND_ERR_SOCKET', 'TimeoutError']);

export function patchOf(version) {
    return /^(\d+\.\d+)(?:\.[\d.]+)?$/.exec(version ?? '')?.[1];
}

function hashId(puuid) {
    return createHash('sha256').update(puuid).digest('hex').slice(0, 32);
}

export function reduceMatch(game, expectedPatch) {
    const info = game?.info;
    if (!game?.metadata?.matchId?.startsWith('KR_') || info?.queueId !== QUEUE ||
        patchOf(info?.gameVersion) !== expectedPatch || info.mapId !== 11 ||
        !Number.isFinite(info.gameDuration) || info.gameDuration < 300 ||
        !Array.isArray(info.participants) || info.participants.length !== 10 ||
        info.participants.some(participant => participant.gameEndedInEarlySurrender)) return null;

    const players = info.participants.filter(player => ROLE_KEYS.includes(player.teamPosition) &&
        [100, 200].includes(player.teamId) && typeof player.win === 'boolean' &&
        typeof player.puuid === 'string' && player.puuid.length > 0 && Number.isInteger(player.championId));
    return players.map(player => ({
        player: hashId(player.puuid), champion: String(player.championId), role: player.teamPosition,
        team: player.teamId, won: player.win,
    }));
}

function increment(map, key, won) {
    let record = map.get(key);
    if (!record) {
        record = { games: 0, wins: 0 };
        map.set(key, record);
    }
    record.games++;
    if (won) record.wins++;
}

function percent(wins, games) {
    return 100 * wins / games;
}

function tierOf(index, total) {
    const percentile = index / total;
    if (percentile < 0.10) return 'S';
    if (percentile < 0.30) return 'A';
    if (percentile < 0.60) return 'B';
    if (percentile < 0.85) return 'C';
    return 'D';
}

function buildRole(overall, versus) {
    const records = [...overall.entries()];
    const total = records.reduce((acc, [, row]) => ({ games: acc.games + row.games, wins: acc.wins + row.wins }),
        { games: 0, wins: 0 });
    const baseline = total.games > 0 ? total.wins / total.games : 0.5;
    const qualified = records.filter(([, row]) => row.games >= SAMPLES_FOR_TIER).length;
    const score = row => (row.wins + (baseline * PRIOR_GAMES)) / (row.games + PRIOR_GAMES);
    records.sort((a, b) => Number(b[1].games >= SAMPLES_FOR_TIER) - Number(a[1].games >= SAMPLES_FOR_TIER) ||
        score(b[1]) - score(a[1]) || b[1].games - a[1].games || a[0].localeCompare(b[0]));
    return {
        rankings: records.map(([championId, row], index) => ({
            championId, rank: index + 1, tier: index < qualified ? tierOf(index, qualified) : '—',
            winRate: percent(row.wins, row.games), games: row.games,
        })),
        matchups: [...versus.entries()].map(([key, row]) => {
            const [championId, opponentId] = key.split(':');
            return { championId, opponentId, winRate: percent(row.wins, row.games), games: row.games };
        }),
    };
}

export function aggregate({ matches, rankedPlayers, champions, patch, generatedAtUtc }) {
    const ids = new Set(champions.map(champion => champion.id));
    const counters = Object.fromEntries(ROLE_KEYS.map(role => [role, { overall: new Map(), versus: new Map() }]));
    for (const players of Object.values(matches)) {
        if (!players) continue;
        const sidesByRole = new Map();
        for (const player of players) {
            const slot = `${player.role}:${player.team}`;
            sidesByRole.set(slot, sidesByRole.has(slot) ? null : player);
        }
        for (const player of sidesByRole.values()) {
            if (!player || !rankedPlayers.has(player.player) || !ids.has(player.champion)) continue;
            const { overall, versus } = counters[player.role];
            increment(overall, player.champion, player.won);
            const opponent = sidesByRole.get(`${player.role}:${300 - player.team}`);
            if (opponent && opponent.champion !== player.champion && ids.has(opponent.champion))
                increment(versus, `${player.champion}:${opponent.champion}`, player.won);
        }
    }
    const roles = Object.fromEntries(ROLE_KEYS.map(role => [role, buildRole(counters[role].overall, counters[role].versus)]));
    if (ROLE_KEYS.every(role => roles[role].rankings.length === 0)) throw new Error('当前版本暂无符合条件的样本。');
    return {
        schemaVersion: 1, patch, region: 'KR', rank: 'DIAMOND_PLUS', queue: QUEUE,
        sourceName: 'Riot Games API · 对位速查分层抽样', sourceUrl: 'https://developer.riotgames.com/apis/',
        generatedAtUtc, champions, roles,
    };
}

function positiveLimit(name, fallback, max) {
    const value = Number(process.env[name] ?? fallback);
    if (!Number.isInteger(value) || value < 1 || value > max) throw new Error(`${name} 须为 1 至 ${max} 的整数。`);
    return value;
}

async function getJson(url, options, minimumIntervalMs = 0) {
    for (let attempt = 0; attempt < 5; attempt++) {
        if (minimumIntervalMs > 0) await delay(minimumIntervalMs);
        let response;
        try {
            response = await fetch(url, { ...options, signal: AbortSignal.timeout(20000), redirect: 'error' });
        } catch (error) {
            const reason = error.cause?.code ?? error.name;
            if (attempt < 2 && RETRYABLE_CONNECTION_ERRORS.has(reason)) {
                await delay(1000 * (2 ** attempt));
                continue;
            }
            throw new Error(`${new URL(url).host} 连接失败（${reason}）。`, { cause: error });
        }
        if (response.ok) return await response.json();
        if (response.status === 401 || response.status === 403) {
            const body = await response.json().catch(() => null);
            const detail = body?.status?.message;
            let hint = '请核对 Riot Developer Portal 中的密钥状态及项目权限';
            if (detail === 'Cannot process request apikey or authorization header is empty') {
                hint = 'Riot 未收到鉴权请求头';
            } else if (typeof detail === 'string' && /^unknown apikey\b/i.test(detail)) {
                hint = 'Riot 不识别这把密钥，请核对 Dashboard 中当前有效的 API Key';
            }
            throw new Error(`${new URL(url).host} 返回 HTTP ${response.status}。${hint}。`);
        }
        const retryAfter = response.headers.get('Retry-After');
        const seconds = retryAfter && /^\d+$/.test(retryAfter) ? Number(retryAfter) : null;
        if (response.body) await response.body.cancel();
        if (response.status === 404) return null;
        if ((response.status === 429 || response.status >= 500) && attempt < 4) {
            await delay(response.status === 429 ? (seconds ?? 60) * 1000 : 1000 * (2 ** attempt));
            continue;
        }
        throw new Error(`${new URL(url).host} 返回 HTTP ${response.status}。`);
    }
}

function rankedPuuids(entries) {
    if (!Array.isArray(entries) || entries.some(row => typeof row.puuid !== 'string' || !row.puuid))
        throw new Error('Riot 排位响应缺少 PUUID，请核对 API 响应格式。');
    return [...new Set(entries.map(row => row.puuid))];
}

function selectPlayers(players, limit) {
    const count = Math.min(players.length, limit);
    if (!count) return [];
    return Array.from({ length: count }, (_, index) => players[Math.floor((index + 0.5) * players.length / count)]);
}

async function writeJson(path, value) {
    await mkdir(dirname(path), { recursive: true });
    const temporary = `${path}.${process.pid}.tmp`;
    await writeFile(temporary, JSON.stringify(value), 'utf8');
    await rename(temporary, path);
}

async function readMatchCache(path, patch) {
    try {
        const cache = JSON.parse(await readFile(path, 'utf8'));
        if (cache.schemaVersion !== 1 || cache.patch !== patch || !cache.matches || Array.isArray(cache.matches))
            throw new Error('采集缓存格式无效。');
        return cache;
    } catch (error) {
        if (error.code === 'ENOENT') return { schemaVersion: 1, patch, matches: {} };
        throw error;
    }
}

async function main() {
    if (process.argv.includes('--check-network')) {
        const realm = await getJson(REALM);
        if (!patchOf(realm?.v)) throw new Error('无法识别当前韩服版本。');
        console.log(`Data Dragon 连通，韩服版本 ${realm.v}。`);
        return;
    }
    const apiKey = process.env.RIOT_API_KEY?.trim();
    if (!apiKey) throw new Error('采集端缺少 RIOT_API_KEY 环境变量。');
    const pages = positiveLimit('PICKDESK_DIAMOND_PAGES', 8, 500);
    const seedsPerGroup = positiveLimit('PICKDESK_SEEDS_PER_GROUP', 100, 10000);
    const matchCount = positiveLimit('PICKDESK_MATCHES_PER_SEED', 30, 100);
    const interval = positiveLimit('PICKDESK_REQUEST_INTERVAL_MS', 125, 60000);
    const output = resolve(process.env.PICKDESK_OUTPUT ?? resolve(ROOT, 'publish', 'snapshot.json'));
    const riot = (host, path) => getJson(`${host}${path}`, { headers: { 'X-Riot-Token': apiKey } }, interval);
    const realm = await getJson(REALM);
    const patch = patchOf(realm?.v);
    const championVersion = realm?.n?.champion;
    if (!patch || !/^\d+\.\d+\.\d+$/.test(championVersion ?? '')) throw new Error('无法识别当前韩服版本。');

    const catalogRoot = `https://ddragon.leagueoflegends.com/cdn/${championVersion}/data`;
    const [english, chinese] = await Promise.all([
        getJson(`${catalogRoot}/en_US/champion.json`), getJson(`${catalogRoot}/zh_CN/champion.json`),
    ]);
    const champions = Object.entries(english.data).map(([id, entry]) => ({
        id: entry.key, name: chinese.data[id]?.name ?? entry.name,
        aliases: [...new Set([id, entry.name, chinese.data[id]?.title].filter(Boolean))],
    }));

    const leaguePath = '/lol/league/v4';
    const groups = [];
    for (const division of ['I', 'II', 'III', 'IV']) {
        const players = new Set();
        for (let page = 1; page <= pages; page++) {
            const rows = await riot(PLATFORM, `${leaguePath}/entries/${QUEUE_NAME}/DIAMOND/${division}?page=${page}`);
            if (Array.isArray(rows) && rows.length === 0) break;
            for (const player of rankedPuuids(rows)) players.add(player);
        }
        groups.push([...players]);
    }
    for (const tier of ['master', 'grandmaster', 'challenger']) {
        const ladder = await riot(PLATFORM, `${leaguePath}/${tier}leagues/by-queue/${QUEUE_NAME}`);
        groups.push(rankedPuuids(ladder?.entries));
    }
    const rankedPlayers = new Set(groups.flat().map(hashId));
    const seeds = new Set(groups.flatMap(group => selectPlayers(group, seedsPerGroup)));
    console.log(`韩服 ${patch}，已识别 ${rankedPlayers.size} 名钻石以上玩家，${seeds.size} 个取样账号。`);

    const cacheDirectory = resolve(process.env.PICKDESK_CACHE_DIR ?? resolve(ROOT, 'stats', '.cache'));
    const cachePath = resolve(cacheDirectory, `${patch}.json`);
    const cache = await readMatchCache(cachePath, patch);
    const ids = new Set();
    let processedSeeds = 0;
    for (const player of seeds) {
        const games = await riot(REGIONAL, `/lol/match/v5/matches/by-puuid/${encodeURIComponent(player)}/ids?queue=${QUEUE}&count=${matchCount}`);
        for (const id of games ?? []) if (/^KR_\d+$/.test(id)) ids.add(id);
        processedSeeds++;
        if (processedSeeds % 100 === 0) console.log(`已查 ${processedSeeds}/${seeds.size} 个账号。`);
    }

    let downloaded = 0;
    for (const id of ids) {
        if (Object.hasOwn(cache.matches, id)) continue;
        const game = await riot(REGIONAL, `/lol/match/v5/matches/${id}`);
        if (game == null) continue;
        cache.matches[id] = reduceMatch(game, patch);
        downloaded++;
        if (downloaded % 100 === 0) {
            await writeJson(cachePath, cache);
            console.log(`已获取 ${downloaded} 场新增对局。`);
        }
    }
    await writeJson(cachePath, cache);

    if (patchOf((await getJson(REALM))?.v) !== patch) throw new Error('采集期间韩服已换版本，请重新运行。');
    const snapshot = aggregate({ matches: cache.matches, rankedPlayers, champions, patch, generatedAtUtc: new Date().toISOString() });
    await writeJson(output, snapshot);
    for (const role of ROLE_KEYS) {
        const stats = snapshot.roles[role];
        const games = stats.rankings.reduce((sum, row) => sum + row.games, 0);
        console.log(`${role}: ${games} 条入样玩家记录，${stats.matchups.length} 组对位。`);
    }
    console.log(`已生成 ${output}`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    main().catch(error => {
        console.error(`采集失败。${error.message}`);
        process.exitCode = 1;
    });
}
