#!/bin/sh
{
  echo "global:"; echo "  scrape_interval: 5s"
  echo "scrape_configs:"; echo "  - job_name: rentcontrol"
  echo "    static_configs:"; echo "      - targets:"
  for v in $(set); do
    case "$v" in
      *_HTTP=*)
        a=${v#*=}; a=${a#\'}; a=${a%\'}; a=${a#http://}
        echo "        - '$a'" ;;
    esac
  done
} > /tmp/prometheus.yml
exec /bin/prometheus --config.file=/tmp/prometheus.yml --storage.tsdb.path=/prometheus
