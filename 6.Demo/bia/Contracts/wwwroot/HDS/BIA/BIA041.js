'use strict';
let $BIA041 = {
    prop: {
        report: null,
        kpis: [],
        items: []
    },

    hook: {
        pageLoad() {
            $demo.start('bia', () => $this.method.load());
        }
    },

    event: {
        btnList_click() {
            const report = $this.prop.report;
            location.href = report ? `/view/BIA/BIA040.html?reportNo=${encodeURIComponent(report.ReportNo)}` : '/view/BIA/BIA040.html';
        },

        btnPrint_click() {
            window.print();
        },

        btnCsv_click() {
            const { report, kpis, items } = $this.prop;
            if (report == null) {
                return;
            }

            const rows = [
                ['보고서 번호', report.ReportNo], ['기준 월', report.ReportMonth], ['상태', report.StatusName], [],
                ['지표', '단위', '실적', '목표', '목표 대비(%)', '전월', '판정'],
                ...kpis.map((kpi) => [kpi.KpiName, kpi.Unit, kpi.ActualValue, kpi.TargetValue, kpi.AchieveRate, kpi.PrevValue, $bia.statusName(kpi)]), [],
                ['품목 코드', '품목', '수량', '매출', '매출총이익', '이익률(%)'],
                ...items.map((item) => [item.ItemCode, item.ItemName, item.Qty, item.SalesAmount, item.MarginAmount, item.MarginRate])
            ];
            const link = document.createElement('a');
            link.href = URL.createObjectURL(new Blob(['\uFEFF' + rows.map((row) => row.map($this.method.toCsvCell).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
            link.download = `bi-report-${report.ReportMonth}-${report.Revision}.csv`;
            link.click();
            URL.revokeObjectURL(link.href);
        }
    },

    method: {
        toCsvCell(value) {
            const text = String(value ?? '');
            const safe = typeof value == 'string' && /^[=+\-@\t\r]/.test(text) ? `'${text}` : text;
            return `"${safe.replaceAll('"', '""')}"`;
        },

        async load() {
            const [report, kpis, items] = await $demo.call({ transactionID: 'BIA040', functionID: 'GD01', values: { ReportNo: syn.$r.query('reportNo') || '' }, outputs: ['Form', 'Grid', 'Grid'] }) || [];
            if (report == null || report.ReportNo === undefined) {
                syn.$l.get('lblTitle').textContent = '보고서를 찾을 수 없습니다';
                syn.$l.get('lblMeta').textContent = '목록에서 보고서를 다시 선택하세요.';
                return;
            }

            $this.prop.report = report;
            $this.prop.kpis = kpis;
            $this.prop.items = items;
            document.title = `${report.ReportMonth} 월간 경영 보고서`;
            syn.$l.get('lblTitle').textContent = document.title;
            syn.$l.get('lblMeta').textContent = `${report.ReportNo} | ${report.RevisionName} | ${report.Status == 'ISSUED' ? `${report.IssuedAt} 발행` : '작성 중 - 숫자가 바뀔 수 있습니다'}`;
            syn.$l.get('lblComment').textContent = report.CommentText || '저장한 해설이 없습니다.';
            syn.$l.get('tblKpi').innerHTML = kpis.map((kpi) => `<tr><td>${$bia.escape(kpi.KpiName)}</td><td class="text-end">${$bia.format(kpi.ActualValue, kpi.Unit)}</td><td class="text-end">${$bia.format(kpi.TargetValue, kpi.Unit)}</td><td class="text-end">${$bia.percent(kpi.AchieveRate)}</td><td class="text-end">${$bia.format(kpi.PrevValue, kpi.Unit)}</td><td class="ps-4">${$bia.statusName(kpi)}</td></tr>`).join('');
            syn.$l.get('tblItem').innerHTML = items.map((item) => `<tr><td>${$bia.escape(item.ItemName)}</td><td class="text-end">${$demo.number(item.Qty)}</td><td class="text-end">${$demo.number(item.SalesAmount)}</td><td class="text-end">${$demo.number(item.MarginAmount)}</td><td class="text-end">${$bia.percent(item.MarginRate)}</td></tr>`).join('');
            await $bia.render('chtItem', items, $bia.itemBarOption(items, 'ItemName', 'SalesAmount'));
            syn.$l.get('imgItem').src = syn.uicontrols.$echarts.getDataURL('chtItem', { type: 'png', pixelRatio: 2, backgroundColor: '#ffffff' });
        }
    }
};
