-- Removes the games of one load run (#423) from a Marten database: their event streams, the
-- GameState snapshots and the GameSummary history rows. Only the ids the run recorded are touched.
--
--   psql "$LOAD_PG" -v ids="$(paste -sd, load-report/load-games.txt)" [-v schema=public] -f cleanup.sql
--
-- `ids` is a comma-separated list of game codes; `schema` is the Marten schema (default public).
\set ON_ERROR_STOP on
\if :{?schema}
\else
  \set schema public
\endif

begin;

create temporary table load_streams on commit drop as
  select 'game-' || trim(code) as id
  from unnest(string_to_array(:'ids', ',')) as code
  where trim(code) ~ '^[0-9]+$';

select count(*) as load_games from load_streams;

delete from :"schema".mt_events          where stream_id in (select id from load_streams);
delete from :"schema".mt_streams         where id        in (select id from load_streams);
delete from :"schema".mt_doc_gamestate   where id        in (select id from load_streams);
delete from :"schema".mt_doc_gamesummary where id        in (select id from load_streams);

commit;
