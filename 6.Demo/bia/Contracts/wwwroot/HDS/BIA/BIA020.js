'use strict';
let $BIA020 = {
    prop: {
        filters: [],
        rows: [],
        dimensions: { ITEM: { groupID: 'item', name: '품목' }, PARTNER: { groupID: 'partner', name: '거래처' }, GRADE: { groupID: 'grade', name: '거래처 등급' } }
    },

    hook: {
        pageLoad() {
            $bia.start('bia', async () => {
                await $bia.loadMonths('ddlBaseMonth');
                $this.method.load();
            });
        }
    },

    event: {
        btnSearch_click() {
            $this.method.load();
        },

        btnExport_click() {
            syn.uicontrols.$auigrid.exportFile('grdResult', { fileName: 'bi-sales.xlsx', exceptHiddenColumn: true });
        },

        chtCompare_click(elID, params) {
            const row = $this.prop.rows.find((item) => item.DimName == params.name);
            if (row) {
                $this.method.drillDown(row);
            }
        }
    },

    method: {
        drillDown(row) {
            const control = syn.$l.get('ddlDimension');
            const dimension = $this.prop.dimensions[control.value];
            if (row.DimKey == '') {
                $this.prop.rows.filter((item) => item.DimKey != '').forEach((item) => $this.method.addFilter(dimension.groupID, 'neq', item.DimKey, `${item.DimName} 제외`));
            }
            else {
                $this.prop.filters = $this.prop.filters.filter((item) => item.groupID != dimension.groupID);
                $this.method.addFilter(dimension.groupID, 'eq', row.DimKey, `${dimension.name}: ${row.DimName}`);
                const next = Object.keys($this.prop.dimensions).find((key) => $this.prop.filters.some((item) => item.groupID == $this.prop.dimensions[key].groupID && item.operator == 'eq') == false);
                control.value = next || control.value;
            }

            $this.method.load();
        },

        addFilter(groupID, operator, key, text) {
            if ($this.prop.filters.some((item) => item.groupID == groupID && item.key == key) == false) {
                $this.prop.filters.push({ groupID: groupID, logic: 'AND', operator: operator, key: key, value: text });
            }
        },

        renderFilters() {
            const container = syn.$l.get('divFilters');
            container.innerHTML = $this.prop.filters.length == 0 ? '<span class="text-secondary">전체</span>' : $this.prop.filters.map((item, index) =>
                `<button type="button" class="btn btn-sm bg-muted-lt" data-index="${index}" aria-label="${$bia.escape(item.value)} 조건 지우기">${$bia.escape(item.value)}<i class="ti ti-x ms-1" aria-hidden="true"></i></button>`).join('');
            container.querySelectorAll('button[data-index]').forEach((button) => button.addEventListener('click', () => {
                $this.prop.filters.splice(Number(button.dataset.index), 1);
                $this.method.load();
            }));
        },

        async load() {
            $this.method.renderFilters();
            const values = {
                BaseMonth: syn.$l.get('ddlBaseMonth').value,
                PeriodType: syn.$l.get('ddlPeriodType').value,
                CompareType: syn.$l.get('ddlCompareType').value,
                Dimension: syn.$l.get('ddlDimension').value,
                TopCount: syn.$l.get('ddlTopCount').value,
                Filters: JSON.stringify($this.prop.filters)
            };
            const result = await $bia.call({ functionID: 'LD01', values: values, outputs: ['Form', 'Grid', 'Grid'] });
            const [lines] = await $bia.call({ functionID: 'LD02', values: values, outputs: ['Grid'] }) || [];
            if (result == null || lines == null) {
                return;
            }

            const [period, rows, trend] = result;
            $this.prop.rows = rows;
            syn.$l.get('lblPeriod').textContent = `${$this.prop.dimensions[values.Dimension].name}별 매출 ${period.StartDate} ~ ${period.EndDate}`;
            syn.uicontrols.$auigrid.setValue('grdResult', rows);
            syn.uicontrols.$auigrid.setValue('grdLine', lines);
            $bia.updateGridState('grdResult', 'lblResultCount', 'divResultEmpty');
            $bia.updateGridState('grdLine', 'lblLineCount', 'divLineEmpty');

            const items = [...rows].reverse();
            $bia.render('chtCompare', rows, $bia.axisOption({
                legend: { top: 0, left: 0, data: ['선택 기간', '비교 기간'] },
                xAxis: { type: 'value', axisLabel: { formatter: (value) => $bia.compact(value) } },
                yAxis: { type: 'category', data: items.map((item) => item.DimName), axisTick: { show: false } },
                series: [
                    { type: 'bar', name: '비교 기간', barMaxWidth: 16, itemStyle: { color: $bia.color.compare, borderRadius: [0, 4, 4, 0] }, data: items.map((item) => item.PrevAmount) },
                    { type: 'bar', name: '선택 기간', barMaxWidth: 16, itemStyle: { color: $bia.color.actual, borderRadius: [0, 4, 4, 0] }, data: items.map((item) => item.SalesAmount) }
                ]
            }));
            $bia.render('chtTrend', trend, $bia.axisOption({
                legend: { show: false },
                xAxis: { type: 'category', data: trend.map((item) => item.FactMonth), axisTick: { show: false } },
                yAxis: { type: 'value', axisLabel: { formatter: (value) => $bia.compact(value) } },
                series: [{ type: 'line', name: '매출', symbolSize: 8, lineStyle: { width: 2 }, itemStyle: { color: $bia.color.actual }, data: trend.map((item) => item.SalesAmount) }]
            }));
        }
    }
};
