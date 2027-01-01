import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const row = (values) => [{ type: 'Row', rows: [values] }];
const sample = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==';

export default async function ({ assert, check, call, callFail }) {
    const workflow = (transactionID, functionID, values) => ['WMS', transactionID, functionID, { inputs: row(values), outputs: ['Form'], endpoint: 'workflow', commandType: 'W' }];
    const d = (transactionID, functionID, values, outputs = ['Form']) => ['WMS', transactionID, functionID, { inputs: row(values), outputs }];
    const sync = async (transactionID) => (await call('WMS', transactionID, 'MD01', { inputs: [...row({ BaseLogID: '' }), ...row({ BaseLogID: '' })], outputs: ['Form'] }))[0];
    const stocks = async (keyword, emptyYN = '') => (await call(...d('WMS010', 'LD01', { WarehouseCode: '', EmptyYN: emptyYN, Keyword: keyword }, ['Grid'])))[0];
    const stockAt = async (locationCode) => (await stocks(locationCode)).find((stock) => stock.LocationCode === locationCode);
    const outbounds = async (keyword = '') => (await call(...d('WMS030', 'LD01', { StatusFilter: '', Keyword: keyword }, ['Grid'])))[0];
    const inbounds = async (keyword = '') => (await call(...d('WMS020', 'LD01', { Status: '', Keyword: keyword }, ['Grid'])))[0];
    const picks = async (outboundNo) => (await call(...d('WMS030', 'LD02', { OutboundNo: outboundNo }, ['Grid', 'Grid'])))[1];
    const jobs = async (jobType) => (await call(...d('WMS040', 'LD01', { JobType: jobType }, ['Grid'])))[0];
    const move = (values) => ['WMS', 'WMS010', 'MD01', { inputs: [...row({ MoveNo: '' }), ...row({ MoveNo: '', Remark: '', ...values })], outputs: ['Form'] }];
    const ship = (values) => d('WMS031', 'UD01', { ReceiverName: '홍길동', VehicleNo: '00가0000', SignatureImage: sample, ...values });
    const eventually = async (title, read) => {
        for (let attempt = 0; attempt < 50; attempt++) {
            const value = await read();
            if (value) {
                return value;
            }

            await new Promise((resolve) => setTimeout(resolve, 200));
        }

        throw new Error(`10초 안에 확인하지 못했습니다: ${title}`);
    };

    await check('워크플로로 공통 기준정보와 WMS 표본 데이터를 초기화한다', async () => {
        const [ready] = await call(...workflow('WMS000', 'ZW01', { Reset: 'Y' }));
        assert.equal(ready.ReadyYN, 'Y');
        const data = await call(...d('WMS000', 'LD01', { Dummy: '' }, ['Form', 'Grid', 'Grid', 'Grid']));
        assert.equal(data[0].InspectCount, 3);
        assert.equal(data[0].PickCount, 2);
        assert.equal(data[0].HandoverCount, 1);
        assert.equal(data[1].length, 2);
    });

    const inboundNo = (await inbounds('SMP-PO-001'))[0].InboundNo;
    await check('검수 수량과 사유 규칙을 지키지 않으면 로트와 재고를 만들지 않는다', async () => {
        await callFail('검수 수량은 1 이상', ...d('WMS021', 'UD01', { InboundNo: inboundNo, ReceivedQty: 321, InspectRemark: '초과' }));
        await callFail('사유를 입력하세요', ...d('WMS021', 'UD01', { InboundNo: inboundNo, ReceivedQty: 310, InspectRemark: '' }));
        assert.equal((await inbounds(inboundNo))[0].Status, 'EXPECTED');
        assert.equal(await stockAt('W02-DOCK'), undefined);
    });

    let lotNo;
    await check('검수하면 로트 번호를 매기고 입고장 재고를 만든다', async () => {
        await callFail('검수를 마친 입고만', ...workflow('WMS021', 'GW01', { InboundNo: inboundNo }));
        const [received] = await call(...d('WMS021', 'UD01', { InboundNo: inboundNo, ReceivedQty: 310, InspectRemark: '포장 파손 10개' }));
        lotNo = received.LotNo;
        assert.match(lotNo, /^LT\d{8}-\d{3}$/);
        assert.equal((await stockAt('W02-DOCK')).OnHand, 310);
        await callFail('이미 검수한 입고', ...d('WMS021', 'UD01', { InboundNo: inboundNo, ReceivedQty: 310, InspectRemark: '다시' }));
    });

    await check('용량을 넘는 적치를 막고 두 로케이션에 나누어 적치한다', async () => {
        const [locations] = await call(...d('WMS011', 'LD01', { WarehouseCode: 'W02', ItemCode: 'RM-030', Qty: 200 }, ['Grid']));
        assert.equal(locations[0].LocationCode, 'B-01-03');
        assert.equal(locations[0].Reason, '같은 품목');
        const put = (toLocation, putQty) => d('WMS021', 'UD02', { InboundNo: inboundNo, ToLocation: toLocation, PutQty: putQty });
        await callFail('남은 용량이 부족', ...put('B-01-03', 310));
        await callFail('다른 창고', ...put('A-02-04', 10));
        await callFail('보관 로케이션을 선택하세요', ...put('W02-STAGE', 10));
        const [first] = await call(...put('B-01-03', 210));
        assert.equal(first.Status, 'RECEIVED');
        assert.equal(first.RemainQty, 100);
        const [second] = await call(...put('B-02-03', 100));
        assert.equal(second.Status, 'STORED');
        assert.equal(await stockAt('W02-DOCK'), undefined);
    });

    await check('command 모듈로 로트 라벨을 만들고 셸 명령이 섞이지 않는다', async () => {
        const [label] = await call(...workflow('WMS021', 'GW01', { InboundNo: inboundNo, Barcode: 'FORGED' }));
        assert.equal(label.ExitCode, 0);
        assert.ok(label.StandardOutput.startsWith('<svg'));
        assert.ok(label.StandardOutput.includes(lotNo));
        assert.ok(label.StandardOutput.includes('센서 케이스'));
        assert.equal(label.StandardOutput.includes('FORGED'), false);
        const [raw] = await call('WMS', 'WMS021', 'GC01', { inputs: row({ Barcode: 'A1', Title: '" ; echo "x" \\', Detail: '<b>' }), outputs: ['Dynamic'], commandType: 'C' });
        assert.ok(raw.StandardOutput.includes('&#34; ; echo &#34;x&#34; \\'));
        assert.ok(raw.StandardOutput.includes('&#60;b&#62;'));
    });

    await check('재고를 옮기고 실사 차이만 조정한다', async () => {
        const [moved] = await call(...move({ LotNo: lotNo, LocationCode: 'B-02-03', ToLocation: 'B-02-01', MoveQty: 40 }));
        assert.match(moved.MoveNo, /^MV\d{8}-\d{3}$/);
        assert.equal((await stockAt('B-02-03')).OnHand, 60);
        await callFail('재고가 부족', ...move({ LotNo: lotNo, LocationCode: 'B-02-03', ToLocation: 'B-02-01', MoveQty: 61 }));
        await callFail('같습니다', ...move({ LotNo: lotNo, LocationCode: 'B-02-03', ToLocation: 'B-02-03', MoveQty: 1 }));
        const history = async () => (await call(...d('WMS010', 'LD02', { LotNo: lotNo }, ['Grid'])))[0].length;
        const before = await history();
        const adjust = (countedQty) => call(...d('WMS010', 'MD02', { LocationCode: 'B-02-03', LotNo: lotNo, CountedQty: countedQty, Remark: '실사' }));
        await adjust(60);
        assert.equal(await history(), before);
        await adjust(58);
        assert.equal(await history(), before + 1);
        assert.equal((await stockAt('B-02-03')).OnHand, 58);
        await adjust(0);
        assert.equal(await stockAt('B-02-03'), undefined);
        await adjust(58);
        assert.equal((await stockAt('B-02-03')).OnHand, 58);
        await callFail('등록되지 않은 로트', ...d('WMS010', 'MD02', { LocationCode: 'B-02-03', LotNo: 'LT00000000-000', CountedQty: 1, Remark: '실사' }));
    });

    const order = (await outbounds('SMP-SO-002'))[0].OutboundNo;
    await check('오래된 로트부터 나누어 할당하고 예약한 재고는 옮기지 못한다', async () => {
        const [state] = await call(...workflow('WMS030', 'UW01', { OutboundNo: order }));
        assert.equal(state.Status, 'ALLOCATED');
        const list = await picks(order);
        const sensor = list.filter((pick) => pick.ItemCode === 'FG-100');
        assert.deepEqual(sensor.map((pick) => [pick.LocationCode, pick.Qty]), [['A-01-01', 20], ['A-01-03', 30]]);
        assert.equal((await stockAt('A-01-01')).Reserved, 20);
        await callFail('예약되어', ...move({ LotNo: sensor[1].LotNo, LocationCode: 'A-01-03', ToLocation: 'A-02-04', MoveQty: 1 }));
        await callFail('할당 대기 상태', ...workflow('WMS030', 'UW01', { OutboundNo: order }));
    });

    await check('재고가 부족하면 워크플로와 데이터베이스가 모두 할당을 막는다', async () => {
        const shortage = (await outbounds('SMP-SO-003'))[0].OutboundNo;
        await callFail('가용 재고가 부족', ...workflow('WMS030', 'UW01', { OutboundNo: shortage }));
        await callFail('재고가 부족해 할당할 수 없습니다', ...d('WMS030', 'UD01', { OutboundNo: shortage }, []));
        assert.equal((await picks(shortage)).length, 0);
    });

    await check('지시와 다른 로트를 스캔하면 거부하고 모두 피킹하면 인계 대기가 된다', async () => {
        const list = await picks(order);
        await callFail('스캔한 로트가 지시와 다릅니다', ...d('WMS030', 'UD02', { OutboundNo: order, PickSeq: list[0].PickSeq, ScanLotNo: 'LT00000000-000' }));
        assert.equal((await picks(order))[0].Status, 'WAIT');
        let state;
        for (const pick of list) {
            [state] = await call(...d('WMS030', 'UD02', { OutboundNo: order, PickSeq: pick.PickSeq, ScanLotNo: pick.LotNo }));
        }

        assert.equal(state.Status, 'PICKED');
        assert.equal((await stockAt('A-01-01')).OnHand, 70);
        assert.equal((await stockAt('A-01-01')).Reserved, 0);
    });

    await check('before 점검을 통과하지 못하면 출고를 저장하지 않는다', async () => {
        const waiting = (await outbounds('SMP-SO-003'))[0].OutboundNo;
        await callFail('피킹을 마친 출고만', ...ship({ OutboundNo: waiting }));
        assert.equal((await jobs('')).length, 0);
    });

    await check('서명이 없으면 저장을 되돌리고 fallback이 실패를 기록한다', async () => {
        await callFail('인수자 서명이 필요합니다', ...ship({ OutboundNo: order, SignatureImage: '' }));
        assert.equal((await outbounds(order))[0].Status, 'PICKED');
        const [failure] = await eventually('fallback 기록', async () => {
            const list = await jobs('FALLBACK');
            return list.length > 0 && list;
        });
        assert.equal(failure.DocNo, order);
    });

    await check('서명을 받고 인계하면 after가 보충 필요 품목을 다시 계산한다', async () => {
        const [shipped] = await call(...ship({ OutboundNo: order }));
        assert.equal(shipped.Status, 'SHIPPED');
        await eventually('after 기록', async () => (await jobs('AFTER')).length === 1);
        const data = await call(...d('WMS000', 'LD01', { Dummy: '' }, ['Form', 'Grid', 'Grid', 'Grid']));
        assert.equal(data[3].find((item) => item.ItemCode === 'FG-300').AvailableQty, 16);
        await callFail('피킹을 마친 출고만', ...ship({ OutboundNo: order }));
        const [events] = await call('DMO', 'DMO000', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Grid'] });
        assert.equal(events.filter((event) => event.DocNo === order && event.EventType === 'STOCK_MOVED').length, 2);
    });

    await check('운송사가 응답하지 않으면 출고는 그대로 두고, 다시 예약하면 송장 번호를 저장한다', async () => {
        const book = workflow('WMS031', 'MW01', { OutboundNo: order });
        await callFail('운송사 시스템에 연결하지 못했습니다', ...book);
        assert.equal((await outbounds(order))[0].Status, 'SHIPPED');
        const server = spawn(process.execPath, [fileURLToPath(new URL('carrier-server.mjs', import.meta.url))]);
        try {
            await new Promise((resolve, reject) => {
                server.stdout.once('data', resolve);
                server.once('exit', () => reject(new Error('운송사 모의 서버를 시작하지 못했습니다. 포트 8499를 확인하세요')));
            });
            const [booked] = await call(...book);
            assert.match(booked.TrackingNo, /^DT\d+$/);
            await callFail('이미 운송을 예약했습니다', ...book);
            const [label] = await call(...workflow('WMS031', 'GW01', { OutboundNo: order }));
            assert.ok(label.StandardOutput.includes(booked.TrackingNo));
        }
        finally {
            server.kill();
        }
    });

    await check('피킹한 출고를 취소하면 재고를 입고장으로 돌려놓는다', async () => {
        const picked = (await outbounds('SMP-SO-001'))[0].OutboundNo;
        await call(...d('WMS030', 'UD03', { OutboundNo: picked }, []));
        assert.equal((await outbounds(picked))[0].Status, 'CANCELED');
        assert.equal((await stockAt('W01-DOCK')).OnHand, 15);
        assert.equal((await picks(picked))[0].Status, 'RETURNED');
        await callFail('현재 상태에서는', ...d('WMS030', 'UD03', { OutboundNo: order }, []));
    });

    await check('업무 이벤트는 여러 번 가져와도 한 번만 반영한다', async () => {
        await sync('WMS020');
        await sync('WMS030');
        const before = [(await inbounds()).length, (await outbounds()).length];
        assert.equal((await sync('WMS020')).EventCount, 0);
        assert.equal((await sync('WMS030')).EventCount, 0);
        assert.deepEqual([(await inbounds()).length, (await outbounds()).length], before);
    });
}
