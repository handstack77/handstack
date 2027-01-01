'use strict';
let $bia = {
    menus: {},

    start(moduleID, onReady) {
        $bia.open(moduleID, onReady).catch((error) => $bia.showError(error.message));
    },

    async open(moduleID, onReady) {
        syn.$w.serviceClientException = (title, message, stack) => $bia.showError(stack || message);
        await $bia.renderMenu(moduleID);

        const projectID = $bia.menus[moduleID] ? $bia.menus[moduleID].projectID : moduleID.toUpperCase();
        const [state] = await $bia.call({ projectID: projectID, transactionID: `${projectID}000`, functionID: 'GD00', outputs: ['Form'] }) || [];
        if (state && state.ReadyYN == 'Y') {
            await onReady();
            return;
        }

        syn.$l.get('divContent').classList.add('hidden');
        const notice = syn.$l.get('divDemoNotice');
        notice.className = 'alert alert-info';
        notice.innerHTML = `<div><h4 class="alert-heading">표본 데이터가 아직 없습니다</h4>
            <div class="text-secondary">업무 데모 화면에서 이 모듈의 초기화를 실행하면 테이블과 표본 데이터가 만들어집니다.</div>
            <a href="/view/DMO/DMO000.html" class="btn btn-primary mt-2">업무 데모로 이동</a></div>`;
    },

    async loadMenu(moduleID) {
        if ($bia.menus[moduleID] === undefined) {
            const response = await fetch(`/${moduleID}/menu.json`);
            $bia.menus[moduleID] = response.ok ? await response.json() : null;
        }

        return $bia.menus[moduleID];
    },

    async renderMenu(moduleID) {
        const menu = await $bia.loadMenu(moduleID);
        const list = syn.$l.get('lstDemoMenu');
        if (menu == null || list == null) {
            return;
        }

        const items = [{ screenID: 'DMO000', title: '업무 데모', url: '/view/DMO/DMO000.html' }, ...menu.screens.map((screen) => ({ ...screen, url: `/view/${menu.projectID}/${screen.screenID}.html` }))];
        const screenID = syn.$w.pageScript.replace('$', '');
        list.innerHTML = items.map((item) => `<li class="nav-item"><a class="nav-link${item.screenID == screenID ? ' active' : ''}"${item.screenID == screenID ? ' aria-current="page"' : ''} href="${item.url}">${item.title}</a></li>`).join('');
    },

    async call(request) {
        const isWorkflow = request.commandType == 'W';
        const outputs = request.outputs || [];
        try {
            const { responseData } = await syn.$w.transactionDirect({
                programID: syn.Config.ApplicationID,
                businessID: request.projectID || syn.$w.pageScript.substring(1, 4),
                transactionID: request.transactionID || syn.$w.pageScript.replace('$', ''),
                functionID: request.functionID,
                dataMapInterface: `Row|${outputs.join(',')}`,
                inputObjects: Object.entries(request.values || { Dummy: '' }).map(([prop, val]) => ({ prop, val })),
                noProgress: request.noProgress === true
            }, null, { commandType: request.commandType || 'D', endpoint: isWorkflow ? 'workflow' : 'transaction' });
            return (responseData || []).map((item) => item.Value ?? item.value);
        }
        catch (error) {
            syn.$l.eventLog('$bia.call', error.message, 'Warning');
            return null;
        }
    },

    errorMessage(errorText) {
        const text = String(errorText || '');
        const lines = text.split('\n').map((line) => line.trim()).filter((line) => line != '' && line.startsWith('at ') == false);
        const constraintIndex = lines.findIndex((line) => line.includes('constraint failed'));
        if (text.includes('UNIQUE constraint failed')) {
            return '이미 등록된 코드입니다. 다른 코드를 입력하세요.';
        }

        if (text.includes('CHECK constraint failed')) {
            return `입력 값이 업무 규칙에 맞지 않습니다. ${text.match(/CHECK constraint failed: ([^\r\n]+)/)[1]}`;
        }

        if (constraintIndex > -1 && lines[constraintIndex + 1]) {
            return lines[constraintIndex + 1];
        }

        const nodeError = text.match(/NodeJS\.InvocationException: ([^\r\n]+)/);
        if (nodeError) {
            return nodeError[1];
        }

        const workflow = text.match(/Workflow (?:검증|실행) 오류 - ([^\r\n]+)/);
        if (workflow) {
            return workflow[1];
        }

        const rule = text.match(/규칙 위반: ([^'\r\n]+)/);
        if (rule) {
            return rule[1];
        }

        const exception = text.match(/InvalidOperationException: ([^\r\n]+)/);
        return exception ? exception[1] : (lines[0] || '요청을 처리하지 못했습니다. 서버 로그를 확인하세요.');
    },

    showError(errorText) {
        if (syn.$w.domainTransactionLoaderEnd) {
            syn.$w.domainTransactionLoaderEnd();
        }

        const alertOptions = $object.clone(syn.$w.alertOptions);
        alertOptions.icon = 'warning';
        syn.$w.alert($bia.errorMessage(errorText), '처리하지 못했습니다', alertOptions);
    },

    confirm(message, title, onConfirm) {
        const alertOptions = $object.clone(syn.$w.alertOptions);
        alertOptions.icon = 'question';
        alertOptions.buttonType = '3';
        syn.$w.alert(message, title, alertOptions, (result) => {
            if (result == 'Yes') {
                onConfirm();
            }
        });
    },

    getRows(gridID) {
        const flatten = (rows) => rows.flatMap((row) => row._$isBranch ? flatten(row.children || []) : [row]);
        return flatten(AUIGrid.getOrgGridData(`#${gridID}`)).filter((row) => !row._$isGroupSumField);
    },

    getChangedRows(gridID) {
        const grid = `#${gridID}`;
        const flagged = (rows, flag) => rows.map((row) => ({ ...row, Flag: flag }));
        return [...flagged(AUIGrid.getAddedRowItems(grid), 'C'), ...flagged(AUIGrid.getEditedRowItems(grid), 'U'), ...flagged(AUIGrid.getRemovedItems(grid), 'D')];
    },

    updateGridState(gridID, countID, emptyID) {
        const count = $bia.getRows(gridID).length;
        const countLabel = syn.$l.get(countID);
        if (countLabel) {
            countLabel.textContent = `${count}건`;
        }

        if (emptyID) {
            $bia.toggleEmpty(gridID, emptyID, count == 0);
        }
    },

    toggleEmpty(gridID, emptyID, isEmpty) {
        syn.$l.get(emptyID).classList.toggle('hidden', isEmpty == false);
        syn.$l.get(gridID).closest('.form-fieldset').classList.toggle('hidden', isEmpty);
        if (isEmpty == false) {
            AUIGrid.resize(`#${gridID}`);
        }
    },

    number(value) {
        return Number(value || 0).toLocaleString('ko-KR');
    },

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

        return unit == '%' ? `${Number(value).toFixed(1)}%` : `${$bia.number(value)}${unit == '원' ? '원' : ` ${unit}`}`;
    },

    percent(value) {
        return value == null ? '-' : `${Number(value).toFixed(1)}%`;
    },

    compact(value) {
        return Math.abs(value) >= 10000 ? `${$bia.number(Math.round(value / 10000))}만` : $bia.number(value);
    },

    async loadMonths(controlID, closedOnly) {
        const [months] = await $bia.call({ transactionID: 'BIA000', functionID: 'LD02', outputs: ['Grid'] }) || [[]];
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
            tooltip: { trigger: 'axis', valueFormatter: (value) => value == null ? '-' : `${$bia.number(value)}원` },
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
