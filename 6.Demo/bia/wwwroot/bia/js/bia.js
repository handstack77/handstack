'use strict';
let $bia = {
    color: { actual: '#257de0', compare: '#a6a6a6', target: '#1f2937' },

    status: {
        GOOD: { name: '달성', badge: 'bg-green-lt', icon: 'check' },
        WARN: { name: '주의', badge: 'bg-yellow-lt', icon: 'alert-triangle' },
        BAD: { name: '미달', badge: 'bg-red-lt', icon: 'x' },
        NONE: { name: '목표 없음', badge: 'bg-muted-lt', icon: 'minus' }
    },

    statusName(kpi) {
        return kpi.Status == 'BAD' && kpi.KpiCode == 'PURCHASE' ? '초과' : $bia.status[kpi.Status].name;
    },

    escape(value) {
        const element = document.createElement('span');
        element.textContent = value ?? '';
        return element.innerHTML;
    },

    format(value, unit) {
        if (value == null) {
            return '-';
        }

        return unit == '%' ? `${Number(value).toFixed(1)}%` : `${$demo.number(value)}${unit == '원' ? '원' : ` ${unit}`}`;
    },

    percent(value) {
        return value == null ? '-' : `${Number(value).toFixed(1)}%`;
    },

    compact(value) {
        return Math.abs(value) >= 10000 ? `${$demo.number(Math.round(value / 10000))}만` : $demo.number(value);
    },

    async loadMonths(controlID, closedOnly) {
        const [months] = await $demo.call({ transactionID: 'BIA000', functionID: 'LD02', outputs: ['Grid'] }) || [[]];
        const control = syn.$l.get(controlID);
        control.innerHTML = months.filter((item) => closedOnly != true || item.ClosedYN == 'Y')
            .map((item) => `<option value="${item.BaseMonth}"${item.DefaultYN == 'Y' ? ' selected' : ''}>${item.BaseMonth}</option>`).join('');
        return months;
    },

    axisOption(extra) {
        return {
            animation: false,
            textStyle: { fontFamily: 'Noto Sans KR, sans-serif' },
            grid: { left: 8, right: 24, top: 36, bottom: 8, containLabel: true },
            legend: { top: 0, left: 0 },
            tooltip: { trigger: 'axis', valueFormatter: (value) => value == null ? '-' : `${$demo.number(value)}원` },
            ...extra
        };
    },

    render(controlID, rows, option) {
        return syn.uicontrols.$echarts.renderChart(controlID, { rows: rows, option: option, setOptionOptions: { notMerge: true } });
    },

    itemBarOption(rows, name, field) {
        const items = [...rows].reverse();
        return $bia.axisOption({
            legend: { show: false },
            grid: { left: 8, right: 72, top: 8, bottom: 8, containLabel: true },
            xAxis: { type: 'value', show: false },
            yAxis: { type: 'category', data: items.map((item) => item[name]), axisTick: { show: false }, axisLine: { show: false } },
            series: [{ type: 'bar', name: '매출', barMaxWidth: 20, itemStyle: { color: $bia.color.actual, borderRadius: [0, 4, 4, 0] }, label: { show: true, position: 'right', formatter: (item) => $bia.compact(item.value) }, data: items.map((item) => item[field]) }]
        });
    }
};
