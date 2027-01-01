const row = (values) => [{ type: 'Row', rows: [values] }];
const localDate = (days = 0) => {
    const date = new Date(Date.now() + days * 86400000);
    return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
};

export default async function ({ assert, check, call, callFail }) {
    const workflow = (transactionID, functionID, values = { Dummy: '' }) => ['SCM', transactionID, functionID, { inputs: row(values), outputs: ['Form'], endpoint: 'workflow', commandType: 'W' }];
    const query = async (transactionID, functionID, values = { Dummy: '' }, outputs = ['Grid'], commandType = 'D') => call('SCM', transactionID, functionID, { inputs: row(values), outputs, commandType });
    const save = (transactionID, functionID, rows) => call('SCM', transactionID, functionID, { inputs: [{ type: 'List', rows }] });
    const stock = async (itemCode) => (await query('SCM020', 'LD03'))[0].find((item) => item.ItemCode === itemCode);
    const lines = async (planNo) => (await query('SCM020', 'LD02', { PlanNo: planNo }))[0];
    const createPlan = async (requiredDate = localDate(30)) => (await call(...workflow('SCM020', 'UW01', { RequiredDate: requiredDate })))[0].PlanNo;
    const setStatus = (siteCode, status, reason = '') => query('SCM030', 'UD01', { SiteCode: siteCode, Status: status, StatusReason: reason }, ['Form']);

    await check('워크플로로 공통 기준정보와 SCM 표본 데이터를 초기화한다', async () => {
        const [ready] = await call(...workflow('SCM000', 'ZW01', { Reset: 'Y' }));
        assert.equal(ready.ReadyYN, 'Y');
        const data = await query('SCM000', 'LD01', undefined, ['Form', 'Grid', 'Grid', 'Grid']);
        assert.equal(data[0].OpenLines, 0);
        assert.equal(data[0].RiskItems, 2);
        assert.equal(data[1].length, 13);
    });

    await check('예측 워크플로가 제품마다 오차가 가장 작은 방법을 고른다', async () => {
        const [result] = await call(...workflow('SCM010', 'UW01'));
        assert.equal(result.ForecastCount, 3);
        const [forecasts] = await query('SCM010', 'LD01', undefined, ['Grid', 'Grid']);
        assert.ok(forecasts.every((item) => item.BaseQty > 0 && item.ErrorRate > 0));
        assert.ok(new Set(forecasts.map((item) => item.Method)).size > 1);
        await callFail('판매 이력이 부족합니다', 'SCM', 'SCM010', 'GF01', { inputs: row({ History: '[{"ItemCode":"FG-100","SalesMonth":"2026-01","Qty":1}]' }), outputs: ['Form'], commandType: 'F' });
    });

    await check('계획 수요는 조정 예측과 확정 수주 가운데 큰 값이다', async () => {
        await save('SCM010', 'MD01', [{ Flag: 'U', ItemCode: 'FG-300', AdjustQty: 10 }]);
        let item = (await query('SCM010', 'LD01', undefined, ['Grid', 'Grid']))[0].find((row) => row.ItemCode === 'FG-300');
        assert.equal(item.DemandQty, item.OpenQty);
        await save('SCM010', 'MD01', [{ Flag: 'U', ItemCode: 'FG-300', AdjustQty: 45 }]);
        item = (await query('SCM010', 'LD01', undefined, ['Grid', 'Grid']))[0].find((row) => row.ItemCode === 'FG-300');
        assert.equal(item.DemandQty, 45);
    });

    await check('같은 수주 이벤트를 두 번 가져오지 않는다', async () => {
        await query('SCM010', 'UD01', undefined, ['Form']);
        const [again] = await query('SCM010', 'UD01', undefined, ['Form']);
        assert.equal(again.ImportCount, 0);
    });

    let planNo;
    await check('제품 부족 수량을 반제품과 자재까지 펼치고 공급 비율대로 나눈다', async () => {
        planNo = await createPlan();
        const planLines = await lines(planNo);
        const quantity = (itemCode, field = 'OrderQty') => planLines.filter((line) => line.ItemCode === itemCode).reduce((sum, line) => sum + line[field], 0);
        const board = planLines.find((line) => line.ItemCode === 'SF-110');
        assert.equal(board.GrossQty, quantity('FG-100') + quantity('FG-200') + quantity('FG-300') * 2);
        const chips = planLines.filter((line) => line.ItemCode === 'RM-010');
        assert.equal(chips.length, 2);
        assert.equal(chips[0].OrderQty, Math.max(50, Math.ceil(chips[0].NetQty * 0.7 / 10) * 10));
        assert.ok(chips.every((line) => line.RequiredDate === board.OrderDate));
        assert.ok(planLines.every((line, index) => index === 0 || planLines[index - 1].BomLevel <= line.BomLevel));
    });

    await check('작성 중인 계획만 수량을 바꾸고 확정하면 이벤트를 남긴다', async () => {
        const otherPlan = await createPlan();
        const part = (await lines(planNo)).at(-1);
        await save('SCM020', 'MD03', [{ Flag: 'U', PlanNo: planNo, LineNo: part.LineNo, OrderQty: part.OrderQty + 1 }]);
        assert.equal((await lines(planNo)).at(-1).OrderQty, part.OrderQty + 1);
        const [confirmed] = await call(...workflow('SCM020', 'UW02', { PlanNo: planNo }));
        assert.equal(confirmed.Status, 'CONFIRMED');
        await callFail('작성 중인 계획만 확정', ...workflow('SCM020', 'UW02', { PlanNo: planNo }));
        await callFail('작성 중인 계획만 수정', 'SCM', 'SCM020', 'MD03', { inputs: [{ type: 'List', rows: [{ Flag: 'U', PlanNo: planNo, LineNo: 1, OrderQty: 1 }] }] });
        await callFail('다른 계획이 확정되었습니다', ...workflow('SCM020', 'UW02', { PlanNo: otherPlan }));
        await callFail('다른 계획이 확정되었습니다', 'SCM', 'SCM020', 'UD01', { inputs: row({ PlanNo: otherPlan }) });
        await query('SCM020', 'UD02', { PlanNo: otherPlan }, []);
        const [events] = await call('DMO', 'DMO000', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Grid'] });
        const buyCount = (await lines(planNo)).filter((line) => line.SupplyTypeName === '구매').length;
        assert.equal(events.filter((event) => event.DocNo === planNo && event.EventType === 'SUPPLY_PLANNED').length, buyCount);
    });

    await check('확정한 수량은 입고 예정으로 잡혀 다시 계산해도 중복 발주하지 않는다', async () => {
        await callFail('부족한 품목이 없어', ...workflow('SCM020', 'UW01', { RequiredDate: localDate(30) }));
        await callFail('필요일을 입력하세요', ...workflow('SCM020', 'UW01', { RequiredDate: '' }));
    });

    await check('하위 자재가 없으면 생산을 완료할 수 없고 입고하면 재고가 늘어난다', async () => {
        const [openLines] = await query('SCM040', 'LD01', { DelayYN: '' });
        const receive = (line) => query('SCM040', 'UD02', { PlanNo: line.PlanNo, LineNo: line.LineNo }, []);
        const product = openLines.find((line) => line.ItemName === '스마트 온도센서');
        await callFail('하위 자재가 부족해', 'SCM', 'SCM040', 'UD02', { inputs: row({ PlanNo: product.PlanNo, LineNo: product.LineNo }) });
        const buyLine = openLines.find((line) => line.SupplyType === 'BUY' && line.ItemName === '센서 케이스');
        const before = await stock('RM-030');
        await receive(buyLine);
        const after = await stock('RM-030');
        assert.equal(after.OnHand, before.OnHand + buyLine.OrderQty);
        assert.equal(after.ScheduledQty, before.ScheduledQty - buyLine.OrderQty);
        await callFail('아직 입고하지 않은 품목만', 'SCM', 'SCM040', 'UD02', { inputs: row({ PlanNo: buyLine.PlanNo, LineNo: buyLine.LineNo }) });
    });

    await check('공급이 중단되면 남은 공급사로 배분하고 공급처가 없으면 확정을 막는다', async () => {
        await callFail('CHECK constraint failed', 'SCM', 'SCM030', 'UD01', { inputs: row({ SiteCode: 'X001', Status: 'DISRUPTED', StatusReason: '' }), outputs: ['Form'] });
        await save('SCM010', 'MD01', [{ Flag: 'U', ItemCode: 'FG-100', AdjustQty: 900 }]);
        await setStatus('X001', 'DISRUPTED', '화재로 가동 중단');
        const shifted = await createPlan();
        assert.deepEqual((await lines(shifted)).filter((line) => line.ItemCode === 'RM-010').map((line) => line.SiteName), ['미래반도체']);
        await setStatus('V001', 'DISRUPTED', '정전');
        const blocked = await createPlan();
        assert.ok((await lines(blocked)).some((line) => line.SiteName === '공급처 없음'));
        await callFail('공급처가 정해지지 않은 품목', ...workflow('SCM020', 'UW02', { PlanNo: blocked }));
        await callFail('공급처가 정해지지 않은 품목', 'SCM', 'SCM020', 'UD01', { inputs: row({ PlanNo: blocked }) });
        await setStatus('V001', 'ACTIVE');
        await setStatus('X001', 'ACTIVE');
    });

    await check('공급망 트리는 부모가 모두 있고 2차 거점까지 펼쳐진다', async () => {
        const [nodes] = await query('SCM030', 'LD01');
        const keys = new Set(nodes.map((node) => node.NodeKey));
        assert.equal(keys.size, nodes.length);
        assert.ok(nodes.every((node) => node.NodeType === 'ROOT' || keys.has(node.ParentKey)));
        assert.ok(nodes.some((node) => node.NodeCode === 'T201'));
    });

    await check('공급사 API에 납품을 요청하고 생산 능력을 넘으면 지연 납기를 받는다', async () => {
        const [started] = await query('SCM040', 'UA01', undefined, ['Form'], 'A');
        assert.equal(started.Status, 'Running');
        const plan = await createPlan(localDate(20));
        await call(...workflow('SCM020', 'UW02', { PlanNo: plan }));
        const planLines = (await query('SCM040', 'LD01', { DelayYN: '' }))[0].filter((line) => line.PlanNo === plan);
        const battery = planLines.find((line) => line.ItemName === '리튬 전지');
        const request = workflow('SCM040', 'UW01', { PlanNo: plan, LineNo: battery.LineNo });
        const [promised] = await call(...request);
        assert.ok(promised.PromisedDate > battery.RequiredDate);
        const [again] = await call(...request);
        assert.equal(again.ShipmentNo, promised.ShipmentNo);
        const [shipments] = await query('SCM040', 'LA01', { SiteCode: 'V003' }, ['Grid'], 'A');
        assert.equal(shipments.filter((item) => item.ShipmentNo === promised.ShipmentNo).length, 1);
        const [delayed] = await query('SCM040', 'LD01', { DelayYN: 'Y' });
        assert.ok(delayed.some((line) => line.ShipmentNo === promised.ShipmentNo && line.DelayDays > 0));
        const make = planLines.find((line) => line.SupplyType === 'MAKE');
        await callFail('생산 품목은 공급사에 요청하지 않습니다', ...workflow('SCM040', 'UW01', { PlanNo: plan, LineNo: make.LineNo }));
    });

    const baseUrl = process.env.HANDSTACK_URL || 'http://localhost:8421';
    await check('forwarder는 등록한 외부 주소만 중계한다', async () => {
        const pipe = (key) => fetch(`${baseUrl}/forwarder/api/proxy/pipe?requestKey=${key}`, { headers: { Accept: 'text/html' } });
        const capacities = await (await pipe('scm-capacity')).json();
        assert.ok(capacities.some((item) => item.SiteCode === 'V003'));
        assert.match(await (await pipe('scm-notice')).text(), /<base href="http:\/\/127\.0\.0\.1:5190\/notice"/);
        assert.equal((await pipe('http://127.0.0.1:5190/api/capacity')).status, 404);
    });

    if (process.env.SCM_SKIP_GRAPH === 'Y') {
        console.log('  - 그래프 점검은 SCM_SKIP_GRAPH=Y로 건너뜁니다');
        return;
    }

    await check('관계형 데이터를 그래프로 옮기고 다시 옮겨도 늘어나지 않는다', async () => {
        const [first] = await call(...workflow('SCM031', 'UW01'));
        const [second] = await call(...workflow('SCM031', 'UW01'));
        assert.ok(first.NodeCount >= 20);
        assert.deepEqual([second.NodeCount, second.LinkCount], [first.NodeCount, first.LinkCount]);
    });

    await check('Cypher로 영향 범위, 숨은 공통 거점, 최장 경로를 찾는다', async () => {
        const graph = async (functionID, siteCode = 'T201') => (await query('SCM031', functionID, { SiteCode: siteCode }, ['Grid'], 'G'))[0];
        const impacts = await graph('LG01');
        assert.deepEqual(new Set(impacts.map((item) => item.ItemCode)), new Set(['FG-100', 'FG-200', 'FG-300']));
        assert.ok(impacts.some((item) => item.ExposureRate === 30 && item.PathText.includes('세방반도체')));
        assert.ok((await graph('LG05')).some((item) => item.PartnerCode === 'C001'));
        const common = await graph('LG02');
        assert.ok(common.some((item) => item.ItemCode === 'RM-010' && item.SiteCode === 'T201' && item.RiskType === '숨은 공통 거점'));
        assert.equal(common.some((item) => item.ItemCode === 'RM-030'), false);
        assert.equal((await graph('LG03')).length, 3);
        const nodes = await graph('LG04', 'X002');
        assert.equal(nodes.find((item) => item.Code === 'RM-030').AffectedYN, 'Y');
        assert.equal(nodes.find((item) => item.Code === 'RM-010').AffectedYN, 'N');
    });
}
