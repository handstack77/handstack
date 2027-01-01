const row = (values) => [{ type: 'Row', rows: [values] }];
const monthOf = (offset) => {
    const now = new Date();
    const date = new Date(now.getFullYear(), now.getMonth() + offset, 1);
    return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}`;
};
const sum = (rows, field) => rows.reduce((total, item) => total + item[field], 0);

export default async function ({ assert, check, call, callFail }) {
    const lastMonth = monthOf(-1);
    const analyze = (values) => call('BIA', 'BIA020', 'LD01', {
        inputs: row({ BaseMonth: lastMonth, PeriodType: 'Y', CompareType: 'YOY', Dimension: 'ITEM', TopCount: 5, Filters: '', ...values }),
        outputs: ['Form', 'Grid', 'Grid']
    });
    const dashboard = (baseMonth = '') => call('BIA', 'BIA000', 'LD01', { inputs: row({ BaseMonth: baseMonth }), outputs: ['Form', 'Grid', 'Grid', 'Grid', 'Grid'] });
    const loadStatus = async () => (await call('BIA', 'BIA010', 'LD01', { outputs: ['Grid', 'Grid'] }));
    const collect = async () => (await call('BIA', 'BIA010', 'UD01', { outputs: ['Form'] }))[0];
    const createReport = async (reportMonth) => (await call('BIA', 'BIA040', 'MD01', { inputs: row({ ReportMonth: reportMonth }), outputs: ['Form'] }))[0];
    const getReport = (reportNo) => call('BIA', 'BIA040', 'GD01', { inputs: row({ ReportNo: reportNo }), outputs: ['Form', 'Grid', 'Grid'] });
    const saveComment = (reportNo, text) => call('BIA', 'BIA040', 'UD01', { inputs: row({ ReportNo: reportNo, CommentText: text, CommentSource: 'MANUAL' }) });
    const report = (functionID, reportNo) => ['BIA', 'BIA040', functionID, { inputs: row({ ReportNo: reportNo }) }];

    await check('워크플로로 공통 기준정보와 BI 표본 데이터를 초기화한다', async () => {
        const [ready] = await call('BIA', 'BIA000', 'ZW01', { inputs: row({ Reset: 'Y' }), outputs: ['Form'], endpoint: 'workflow', commandType: 'W' });
        assert.equal(ready.ReadyYN, 'Y');
    });

    await check('기준 월을 비우면 지난달 지표와 12개월 추이를 조회한다', async () => {
        const [header, kpis, trend, items, activities] = await dashboard();
        assert.equal(header.BaseMonth, lastMonth);
        assert.deepEqual(kpis.map((kpi) => kpi.KpiCode), ['SALES', 'MARGIN_RATE', 'PURCHASE', 'PRODUCTION']);
        assert.equal(trend.length, 12);
        assert.equal(sum(items, 'SalesAmount'), kpis[0].ActualValue);
        assert.equal(activities.length, 6);
    });

    await check('달성률과 판정은 높을수록 좋은 지표와 낮을수록 좋은 지표를 구분한다', async () => {
        for (let offset = -12; offset < 0; offset++) {
            const [, kpis] = await dashboard(monthOf(offset));
            for (const kpi of kpis.filter((item) => item.AchieveRate != null)) {
                const good = kpi.Direction === 'UP' ? kpi.AchieveRate >= 100 : kpi.AchieveRate <= 100;
                assert.equal(kpi.Status === 'GOOD', good, `${monthOf(offset)} ${kpi.KpiCode}`);
            }
        }
    });

    await check('사전 조회가 기준 기간과 비교 기간을 계산한다', async () => {
        const period = async (baseMonth, periodType, compareType) => {
            const [header] = await analyze({ BaseMonth: baseMonth, PeriodType: periodType, CompareType: compareType });
            return [header.StartDate, header.EndDate, header.PrevStartDate, header.PrevEndDate];
        };
        assert.deepEqual(await period('2026-03', 'M', 'PREV'), ['2026-03-01', '2026-03-31', '2026-02-01', '2026-02-28']);
        assert.deepEqual(await period('2026-05', 'Q', 'PREV'), ['2026-04-01', '2026-05-31', '2026-01-01', '2026-02-28']);
        assert.deepEqual(await period('2026-05', 'Y', 'YOY'), ['2026-01-01', '2026-05-31', '2025-01-01', '2025-05-31']);
    });

    await check('상위 항목만 남기고 나머지를 기타로 묶어도 합계가 같다', async () => {
        const [, full] = await analyze({ Dimension: 'PARTNER', TopCount: 10 });
        const [, top] = await analyze({ Dimension: 'PARTNER', TopCount: 2 });
        assert.equal(top.length, 3);
        assert.equal(top[2].DimName, '기타');
        assert.equal(sum(top, 'SalesAmount'), sum(full, 'SalesAmount'));
        assert.equal(sum(top, 'PrevAmount'), sum(full, 'PrevAmount'));
    });

    await check('필터는 등록한 항목만 바인딩 값으로 적용한다', async () => {
        const filters = JSON.stringify([{ groupID: 'item', logic: 'AND', operator: 'eq', key: 'FG-100', value: '스마트 온도센서' }]);
        const [, items, trend] = await analyze({ Filters: filters });
        assert.deepEqual(items.map((item) => item.DimKey), ['FG-100']);
        const [, partners] = await analyze({ Filters: filters, Dimension: 'PARTNER' });
        assert.equal(sum(partners, 'SalesAmount'), items[0].SalesAmount);
        assert.equal(trend.length, 12);
        const [lines] = await call('BIA', 'BIA020', 'LD02', { inputs: row({ BaseMonth: lastMonth, PeriodType: 'M', CompareType: 'YOY', Filters: filters }), outputs: ['Grid'] });
        assert.ok(lines.length > 0);
        const [, injected] = await analyze({ Filters: JSON.stringify([{ groupID: 'item', logic: 'AND', operator: 'eq', key: "' OR 1=1 --", value: '' }]) });
        assert.equal(injected.length, 0);
        await callFail('', 'BIA', 'BIA020', 'LD01', { inputs: row({ BaseMonth: lastMonth, PeriodType: 'M', CompareType: 'YOY', Dimension: 'ITEM', TopCount: 5, Filters: JSON.stringify([{ groupID: 'cost', logic: 'AND', operator: 'eq', key: '1', value: '' }]) }), outputs: ['Form', 'Grid', 'Grid'] });
    });

    await check('수집은 여러 번 실행해도 같은 이벤트를 두 번 담지 않는다', async () => {
        await collect();
        const [before] = await loadStatus();
        const again = await collect();
        assert.equal(again.InsertedCount, 0);
        assert.equal(again.RemovedCount, 0);
        const [after, logs] = await loadStatus();
        assert.deepEqual(after, before);
        assert.equal(logs[0].InsertedCount, 0);
        for (const type of after) {
            assert.equal(type.LoadedCount, type.EventCount, type.EventType);
            assert.equal(type.PendingCount + type.OrphanCount, 0, type.EventType);
        }
    });

    await check('목표를 저장하고 100%를 넘는 이익률 목표는 거부한다', async () => {
        const year = lastMonth.slice(0, 4);
        const load = async () => (await call('BIA', 'BIA030', 'LD01', { inputs: row({ TargetYear: year }), outputs: ['Grid'] }))[0];
        const target = (await load()).find((item) => item.TargetMonth === lastMonth);
        const { SalesActual, MarginActual, PurchaseActual, ProductionActual, LockName, ...values } = target;
        const save = (changes) => ['BIA', 'BIA030', 'MD01', { inputs: [{ type: 'List', rows: [{ Flag: 'U', ...values, ...changes }] }] }];
        await call(...save({ SalesTarget: 1234000, MarginTarget: 35.5 }));
        const saved = (await load()).find((item) => item.TargetMonth === lastMonth);
        assert.equal(saved.SalesTarget, 1234000);
        assert.equal(saved.MarginTarget, 35.5);
        await callFail('CHECK constraint failed', ...save({ SalesTarget: 1, MarginTarget: 120 }));
        assert.equal((await load()).find((item) => item.TargetMonth === lastMonth).SalesTarget, 1234000);
    });

    await check('전년 실적과 증가율로 목표를 만들고 전년 실적이 없으면 바꾸지 않는다', async () => {
        const apply = async (year, rate) => (await call('BIA', 'BIA030', 'UD01', { inputs: row({ TargetYear: year, GrowthRate: rate }), outputs: ['Form'] }))[0];
        const year = lastMonth.slice(0, 4);
        const applied = await apply(year, 10);
        assert.ok(applied.AppliedCount > 0);
        const [, kpis] = await dashboard(lastMonth);
        const [, previous] = await dashboard(`${Number(year) - 1}${lastMonth.slice(4)}`);
        assert.equal(kpis[0].TargetValue, Math.round(previous[0].ActualValue * 1.1 / 10000) * 10000);
        assert.equal((await apply('1999', 10)).AppliedCount, 0);
        assert.equal((await apply(year, 500)).AppliedCount, 0);
    });

    let first;
    await check('보고서 번호와 차수를 정하고 한 달에 작성본을 하나만 허용한다', async () => {
        first = await createReport(lastMonth);
        assert.match(first.ReportNo, /^BR\d{8}-\d{3}$/);
        assert.equal(first.Revision, 1);
        await callFail('작성 중인 보고서가 있습니다', 'BIA', 'BIA040', 'MD01', { inputs: row({ ReportMonth: lastMonth }), outputs: ['Form'] });
        await callFail('이미 끝난 달만', 'BIA', 'BIA040', 'MD01', { inputs: row({ ReportMonth: monthOf(0) }), outputs: ['Form'] });
        const other = await createReport(monthOf(-2));
        assert.equal(Number(other.ReportNo.slice(-3)), Number(first.ReportNo.slice(-3)) + 1);
        await call(...report('DD01', other.ReportNo));
        assert.equal((await getReport(first.ReportNo))[1].length, 4);
    });

    await check('근거 문장의 숫자가 보고서 지표와 같다', async () => {
        const [, kpis] = await getReport(first.ReportNo);
        const [facts] = await call(...report('GD02', first.ReportNo).slice(0, 3), { inputs: row({ ReportNo: first.ReportNo }), outputs: ['Form'] });
        assert.ok(facts.FactsText.includes(kpis[0].ActualValue.toLocaleString('en-US')));
        assert.ok(facts.RuleText.startsWith('매출 실적은'));
    });

    await check('구매 금액이 한도를 넘으면 미달이 아니라 초과로 설명한다', async () => {
        const [targets] = await call('BIA', 'BIA030', 'LD01', { inputs: row({ TargetYear: lastMonth.slice(0, 4) }), outputs: ['Grid'] });
        const { TargetMonth, SalesTarget, MarginTarget, PurchaseTarget, ProductionTarget } = targets.find((item) => item.TargetMonth === lastMonth);
        const save = (purchaseTarget) => call('BIA', 'BIA030', 'MD01', { inputs: [{ type: 'List', rows: [{ Flag: 'U', TargetMonth, SalesTarget, MarginTarget, PurchaseTarget: purchaseTarget, ProductionTarget }] }] });
        await save(1);
        const [facts] = await call('BIA', 'BIA040', 'GD02', { inputs: row({ ReportNo: first.ReportNo }), outputs: ['Form'] });
        await save(PurchaseTarget);
        for (const text of [facts.FactsText, facts.RuleText]) {
            const line = text.split('\n').find((item) => item.includes('구매 금액'));
            assert.ok(line.includes('목표 초과'), line);
        }
    });

    await check('LLM에 연결하지 못해도 보고서는 바뀌지 않는다', async () => {
        const [before] = await getReport(first.ReportNo);
        try {
            const [draft] = await call('BIA', 'BIA040', 'GP01', { inputs: row({ ReportNo: first.ReportNo, Focus: '' }), outputs: ['Form'], commandType: 'P' });
            assert.ok(draft.PromptResult.length > 0);
        } catch (error) {
            assert.ok(error.message.includes('GP01 거래 실패'), error.message);
            console.log('    LLM에 연결하지 못해 초안 생성은 건너뜁니다');
        }
        assert.deepEqual((await getReport(first.ReportNo))[0], before);
    });

    await check('해설이 없으면 발행할 수 없고, 발행하면 숫자와 목표가 고정된다', async () => {
        await callFail('해설을 입력하고 저장한 뒤', ...report('UD02', first.ReportNo));
        await saveComment(first.ReportNo, '매출이 늘었습니다.');
        const [, kpis, items] = await getReport(first.ReportNo);
        await call(...report('UD02', first.ReportNo));
        const [issued, issuedKpis, issuedItems] = await getReport(first.ReportNo);
        assert.equal(issued.Status, 'ISSUED');
        assert.deepEqual(issuedKpis, kpis);
        assert.deepEqual(issuedItems, items);
        await callFail('발행한 보고서는 수정할 수 없습니다', 'BIA', 'BIA040', 'UD01', { inputs: row({ ReportNo: first.ReportNo, CommentText: '변경', CommentSource: 'MANUAL' }) });
        await callFail('발행한 보고서는 수정할 수 없습니다', ...report('UD02', first.ReportNo));
        await callFail('발행한 보고서는 삭제할 수 없습니다', ...report('DD01', first.ReportNo));
        await callFail('목표는 바꿀 수 없습니다', 'BIA', 'BIA030', 'MD01', { inputs: [{ type: 'List', rows: [{ Flag: 'U', TargetMonth: lastMonth, SalesTarget: 1, MarginTarget: 1, PurchaseTarget: 1, ProductionTarget: 1 }] }] });
    });

    await check('발행한 달은 차수를 올린 정정본으로 다시 작성한다', async () => {
        const revision = await createReport(lastMonth);
        assert.equal(revision.Revision, 2);
        await call(...report('DD01', revision.ReportNo));
    });
}
