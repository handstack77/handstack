'use strict';
let $BIA000 = {
    hook: {
        pageLoad() {
            $demo.start('bia', async () => {
                await $bia.loadMonths('ddlBaseMonth');
                $this.method.load();
            });
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        ddlBaseMonth_change() {
            $this.method.load();
        },

        chtSales_click(elID, params) {
            $this.method.selectMonth(params.name);
        },

        grdTrend_rowDoubleClick(elID, rowIndex, row) {
            $this.method.selectMonth(row.KpiMonth);
        }
    },

    method: {
        selectMonth(month) {
            const control = syn.$l.get('ddlBaseMonth');
            if ([...control.options].some((option) => option.value == month)) {
                control.value = month;
                $this.method.load();
            }
        },

        async load() {
            const result = await $demo.call({ functionID: 'LD01', values: { BaseMonth: syn.$l.get('ddlBaseMonth').value }, outputs: ['Form', 'Grid', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [header, kpis, trend, items, activities] = result;
            syn.$l.get('lblLoaded').textContent = `마지막 수집 ${header.LoadedAt}`;
            const pending = syn.$l.get('lnkPending');
            pending.classList.toggle('hidden', header.PendingCount == 0);
            pending.textContent = `미수집 이벤트 ${$demo.number(header.PendingCount)}건 확인`;

            $this.method.renderKpis(kpis);
            $this.method.renderCharts(trend, items);
            syn.uicontrols.$opengrid.setValue('grdTrend', trend);
            syn.uicontrols.$opengrid.setValue('grdItem', items);
            syn.uicontrols.$opengrid.setValue('grdActivity', activities);
        },

        renderKpis(kpis) {
            syn.$l.get('divKpi').innerHTML = kpis.map((kpi) => {
                const status = $bia.status[kpi.Status];
                const change = kpi.PrevValue == null || kpi.ActualValue == null ? '' : kpi.Unit == '%'
                    ? `${(kpi.ActualValue - kpi.PrevValue).toFixed(1)}%p`
                    : $bia.percent(kpi.PrevValue == 0 ? null : 100 * (kpi.ActualValue - kpi.PrevValue) / kpi.PrevValue);
                return `<div class="col-12 col-sm-6 col-xl-3">
                    <div class="card card-sm">
                        <div class="card-body">
                            <div class="d-flex align-items-center">
                                <div class="subheader">${$bia.escape(kpi.KpiName)}</div>
                                <span class="badge ${status.badge} ms-auto"><i class="ti ti-${status.icon} me-1" aria-hidden="true"></i>${$bia.statusName(kpi)}</span>
                            </div>
                            <div class="h1 mb-1">${$bia.format(kpi.ActualValue, kpi.Unit)}</div>
                            <div class="text-secondary">목표 ${$bia.format(kpi.TargetValue, kpi.Unit)}, 목표 대비 ${$bia.percent(kpi.AchieveRate)}</div>
                            <div class="text-secondary">전월 대비 ${change == '' ? '-' : change}</div>
                        </div>
                    </div>
                </div>`;
            }).join('');
        },

        renderCharts(trend, items) {
            $bia.render('chtSales', trend, $bia.axisOption({
                xAxis: { type: 'category', data: trend.map((item) => item.KpiMonth), axisTick: { show: false } },
                yAxis: { type: 'value', axisLabel: { formatter: (value) => $bia.compact(value) } },
                series: [
                    { type: 'bar', name: '매출', barMaxWidth: 24, itemStyle: { color: $bia.color.actual, borderRadius: [4, 4, 0, 0] }, data: trend.map((item) => item.SalesAmount) },
                    { type: 'scatter', name: '목표', symbol: 'rect', symbolSize: [30, 3], itemStyle: { color: $bia.color.target }, data: trend.map((item) => item.SalesTarget) }
                ]
            }));
            $bia.render('chtItem', items, $bia.itemBarOption(items, 'ItemName', 'SalesAmount'));
            syn.uicontrols.$chartjs.setConfig('chtMargin', {
                type: 'line',
                data: {
                    labels: trend.map((item) => item.KpiMonth),
                    datasets: [
                        { label: '실적', data: trend.map((item) => item.MarginRate), borderColor: $bia.color.actual, backgroundColor: $bia.color.actual, borderWidth: 2, pointRadius: 4 },
                        { label: '목표', data: trend.map((item) => item.MarginTarget), borderColor: $bia.color.target, backgroundColor: $bia.color.target, borderWidth: 2, borderDash: [5, 4], pointRadius: 0 }
                    ]
                },
                options: { interaction: { mode: 'index', intersect: false }, scales: { x: { grid: { display: false } } } }
            });
        }
    }
};
