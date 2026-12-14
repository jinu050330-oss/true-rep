-- =====================================================================
-- TRUE REP Live: Supabase server setup (run once in SQL Editor)
--   - PC (session owner) is the only writer of true_rep_live
--   - Smartphones become read-only viewers through QR pairing (RPC)
--   - All access goes through Supabase Auth (anonymous sign-in) + RLS
--   Frontend uses ONLY the publishable key. Never ship service_role/secret keys.
-- =====================================================================

create extension if not exists pgcrypto with schema extensions;

-- ---------------------------------------------------------------------
-- 1. true_rep_sessions: owner + pairing secret hash
--    (columns are added only if missing; adjust if your table differs)
-- ---------------------------------------------------------------------
alter table public.true_rep_sessions
  add column if not exists owner_id uuid default auth.uid() references auth.users(id) on delete cascade,
  add column if not exists pair_code_hash text,
  add column if not exists pair_expires_at timestamptz,
  add column if not exists created_at timestamptz not null default now();

alter table public.true_rep_sessions alter column owner_id set default auth.uid();

-- ---------------------------------------------------------------------
-- 2. true_rep_live: one latest-state row per session
-- ---------------------------------------------------------------------
create unique index if not exists true_rep_live_session_id_key
  on public.true_rep_live (session_id);

do $$ begin
  alter table public.true_rep_live
    add constraint true_rep_live_session_fk
    foreign key (session_id) references public.true_rep_sessions(id) on delete cascade;
exception when duplicate_object then null; end $$;

do $$ begin
  alter table public.true_rep_live
    add constraint true_rep_live_values_chk
    check (level between 0 and 1 and mode in ('break','balance') and rep_count >= 0 and hold_seconds >= 0);
exception when duplicate_object then null; end $$;

alter table public.true_rep_live alter column updated_at set default now();

-- server clock wins for updated_at
create or replace function public.true_rep_touch_updated_at()
returns trigger language plpgsql set search_path = '' as $$
begin new.updated_at := now(); return new; end $$;

drop trigger if exists true_rep_live_touch on public.true_rep_live;
create trigger true_rep_live_touch before insert or update on public.true_rep_live
  for each row execute function public.true_rep_touch_updated_at();

-- ---------------------------------------------------------------------
-- 3. Paired viewers (smartphones). Rows are created only by the RPC below.
-- ---------------------------------------------------------------------
create table if not exists public.true_rep_session_viewers (
  session_id uuid not null references public.true_rep_sessions(id) on delete cascade,
  viewer_id  uuid not null default auth.uid() references auth.users(id) on delete cascade,
  paired_at  timestamptz not null default now(),
  primary key (session_id, viewer_id)
);

-- ---------------------------------------------------------------------
-- 4. Row Level Security
-- ---------------------------------------------------------------------
alter table public.true_rep_sessions        enable row level security;
alter table public.true_rep_live            enable row level security;
alter table public.true_rep_session_viewers enable row level security;

-- sessions: only the owner (PC) can see / create / update / delete
drop policy if exists "sessions owner select" on public.true_rep_sessions;
drop policy if exists "sessions owner insert" on public.true_rep_sessions;
drop policy if exists "sessions owner update" on public.true_rep_sessions;
drop policy if exists "sessions owner delete" on public.true_rep_sessions;
create policy "sessions owner select" on public.true_rep_sessions for select to authenticated
  using (owner_id = (select auth.uid()));
create policy "sessions owner insert" on public.true_rep_sessions for insert to authenticated
  with check (owner_id = (select auth.uid()));
create policy "sessions owner update" on public.true_rep_sessions for update to authenticated
  using (owner_id = (select auth.uid())) with check (owner_id = (select auth.uid()));
create policy "sessions owner delete" on public.true_rep_sessions for delete to authenticated
  using (owner_id = (select auth.uid()));

-- live: owner reads/writes, paired viewers read only
drop policy if exists "live owner or viewer select" on public.true_rep_live;
drop policy if exists "live owner insert" on public.true_rep_live;
drop policy if exists "live owner update" on public.true_rep_live;
create policy "live owner or viewer select" on public.true_rep_live for select to authenticated
  using (
    exists (select 1 from public.true_rep_sessions s
            where s.id = true_rep_live.session_id and s.owner_id = (select auth.uid()))
    or exists (select 1 from public.true_rep_session_viewers v
            where v.session_id = true_rep_live.session_id and v.viewer_id = (select auth.uid()))
  );
create policy "live owner insert" on public.true_rep_live for insert to authenticated
  with check (exists (select 1 from public.true_rep_sessions s
                      where s.id = true_rep_live.session_id and s.owner_id = (select auth.uid())));
create policy "live owner update" on public.true_rep_live for update to authenticated
  using (exists (select 1 from public.true_rep_sessions s
                 where s.id = true_rep_live.session_id and s.owner_id = (select auth.uid())))
  with check (exists (select 1 from public.true_rep_sessions s
                      where s.id = true_rep_live.session_id and s.owner_id = (select auth.uid())));
-- (no delete policy: nobody deletes live rows from the client)

-- viewers: a phone may see its own pairing rows; no direct insert/update/delete
drop policy if exists "viewers self select" on public.true_rep_session_viewers;
create policy "viewers self select" on public.true_rep_session_viewers for select to authenticated
  using (viewer_id = (select auth.uid()));

-- ---------------------------------------------------------------------
-- 5. QR pairing RPC: verifies the one-time secret from the QR, then
--    registers the caller as a read-only viewer of that session.
-- ---------------------------------------------------------------------
create or replace function public.pair_true_rep_session(p_session_id uuid, p_pair_secret text)
returns boolean
language plpgsql
security definer
set search_path = ''
as $$
declare
  v_uid uuid := auth.uid();
  v_ok  boolean;
begin
  if v_uid is null or p_pair_secret is null or length(p_pair_secret) < 16 then
    return false;
  end if;

  select (s.pair_code_hash = encode(extensions.digest(p_pair_secret, 'sha256'), 'hex')
          and s.pair_expires_at > now())
    into v_ok
    from public.true_rep_sessions s
   where s.id = p_session_id;

  if coalesce(v_ok, false) is false then
    return false;
  end if;

  insert into public.true_rep_session_viewers (session_id, viewer_id)
  values (p_session_id, v_uid)
  on conflict do nothing;

  return true;
end $$;

revoke all on function public.pair_true_rep_session(uuid, text) from public, anon;
grant execute on function public.pair_true_rep_session(uuid, text) to authenticated;

-- ---------------------------------------------------------------------
-- 6. Realtime: broadcast changes of true_rep_live (RLS is applied per subscriber)
-- ---------------------------------------------------------------------
do $$ begin
  alter publication supabase_realtime add table public.true_rep_live;
exception when duplicate_object then null; end $$;
