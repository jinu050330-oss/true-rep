-- =====================================================================
-- TRUE REP Live: 비공개 Realtime Broadcast 권한 (SQL Editor에서 한 번 실행)
--   true_rep_realtime.sql을 먼저 실행한 상태여야 합니다.
--
--   채널 이름: true-rep:<session_id>   (클라이언트는 config.private = true 로 접속)
--   - 보내기(PC): 세션 소유자(owner_id)만
--   - 받기(휴대폰): 세션 소유자 + QR 페어링으로 등록된 뷰어만
--   - 로그인하지 않은 사용자(anon)는 접속 자체가 거부됩니다.
--   DB 테이블(true_rep_live)과 기존 RLS는 바꾸지 않습니다. 최신 상태 저장·재접속 복구용으로 그대로 씁니다.
-- =====================================================================

-- 채널 이름에서 세션 ID를 꺼내 권한을 확인한다.
-- security definer: 뷰어는 true_rep_sessions를 직접 읽을 수 없으므로 함수 안에서만 확인한다.
create or replace function public.true_rep_topic_access(p_topic text, p_write boolean)
returns boolean
language plpgsql
stable
security definer
set search_path = ''
as $$
declare
  v_uid uuid := auth.uid();
  v_id  uuid;
begin
  if v_uid is null or p_topic is null
     or p_topic !~ '^true-rep:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$' then
    return false;
  end if;
  v_id := substr(p_topic, 10)::uuid;

  if exists (select 1 from public.true_rep_sessions s
             where s.id = v_id and s.owner_id = v_uid) then
    return true;                       -- PC(소유자): 보내기·받기
  end if;
  if p_write then
    return false;                      -- 뷰어는 보낼 수 없음
  end if;
  return exists (select 1 from public.true_rep_session_viewers v
                 where v.session_id = v_id and v.viewer_id = v_uid);  -- 페어링된 휴대폰: 받기만
end $$;

revoke all on function public.true_rep_topic_access(text, boolean) from public, anon;
grant execute on function public.true_rep_topic_access(text, boolean) to authenticated;

-- Realtime 비공개 채널 권한은 realtime.messages의 RLS로 결정된다.
alter table realtime.messages enable row level security;

drop policy if exists "true rep broadcast receive" on realtime.messages;
drop policy if exists "true rep broadcast send"    on realtime.messages;

create policy "true rep broadcast receive" on realtime.messages
  for select to authenticated
  using (
    realtime.messages.extension in ('broadcast', 'presence')
    and (select public.true_rep_topic_access((select realtime.topic()), false))
  );

create policy "true rep broadcast send" on realtime.messages
  for insert to authenticated
  with check (
    realtime.messages.extension = 'broadcast'
    and (select public.true_rep_topic_access((select realtime.topic()), true))
  );

-- ---------------------------------------------------------------------
-- 대시보드 설정 (SQL 아님, 권장)
--   Realtime > Settings > "Allow public access" 를 끄면 비공개 채널만 허용됩니다.
--   끄기 전에 새 버전 사이트가 배포되어 있어야 합니다. (이전 버전은 공개 채널을 씁니다)
-- ---------------------------------------------------------------------
