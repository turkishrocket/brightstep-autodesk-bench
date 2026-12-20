#!/usr/bin/env bash
cd /Users/eralpb/plugins/companies/autodesk/addins
RC=_shared/Licensing/release-check.sh
out=/tmp/ks-qa4/rc-real; mkdir -p $out
while read -r dir code name; do
  hosts=( $dir/dist/$name.bundle/Contents/20*/$name.dll )
  all=( $dir/dist/$name.bundle/Contents/20*/*.dll )
  echo "== $dir ($code) host-dlls=${#hosts[@]}"
  bash $RC $dir $code "${hosts[@]}" > $out/$dir.host.txt 2>&1; echo "host exit $?"; cat $out/$dir.host.txt
  echo "-- with every bundle dll (${#all[@]})"
  bash $RC $dir $code "${all[@]}" > $out/$dir.all.txt 2>&1; echo "all exit $?"; grep -v "no prod-1\|does not hold" $out/$dir.all.txt | head; grep -c "Core.dll: does not hold the product code" $out/$dir.all.txt
done <<L
schedules-excel schedules-to-excel SchedulesToExcel
delete-level delete-level-safely DeleteLevelSafely
room-data-sheets room-data-sheets RoomDataSheets
L
