'use strict';
let $acc = {
    menus: {},

    async open(moduleID, onReady) {
        syn.$w.serviceClientException = (title, message, stack) => $acc.showError(stack || message);
        await $acc.renderMenu(moduleID);

        const projectID = $acc.menus[moduleID] ? $acc.menus[moduleID].projectID : moduleID.toUpperCase();
        const [state] = await $acc.call({ projectID: projectID, transactionID: `${projectID}000`, functionID: 'GD00', outputs: ['Form'] }) || [];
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
        if ($acc.menus[moduleID] === undefined) {
            const response = await fetch(`/${moduleID}/menu.json`);
            $acc.menus[moduleID] = response.ok ? await response.json() : null;
        }

        return $acc.menus[moduleID];
    },

    async renderMenu(moduleID) {
        const menu = await $acc.loadMenu(moduleID);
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
            syn.$l.eventLog('$acc.call', error.message, 'Warning');
            return null;
        }
    },

    errorMessage(errorText) {
        const text = String(errorText || '');
        const rules = [...text.matchAll(/규칙 위반: ([^;'\r\n]+)/g)].map((match) => match[1]);
        if (rules.length > 0) {
            return rules.join('\n');
        }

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

        const exception = text.match(/InvalidOperationException: ([^\r\n]+)/);
        return exception ? exception[1] : (lines[0] || '요청을 처리하지 못했습니다. 서버 로그를 확인하세요.');
    },

    showError(errorText) {
        if (syn.$w.domainTransactionLoaderEnd) {
            syn.$w.domainTransactionLoaderEnd();
        }

        const alertOptions = $object.clone(syn.$w.alertOptions);
        alertOptions.icon = 'warning';
        syn.$w.alert($acc.errorMessage(errorText), '처리하지 못했습니다', alertOptions);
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
        const count = $acc.getRows(gridID).length;
        const countLabel = syn.$l.get(countID);
        if (countLabel) {
            countLabel.textContent = `${count}건`;
        }

        if (emptyID) {
            $acc.toggleEmpty(gridID, emptyID, count == 0);
        }
    },

    toggleEmpty(gridID, emptyID, isEmpty) {
        syn.$l.get(emptyID).classList.toggle('hidden', isEmpty == false);
        syn.$l.get(gridID).closest('.form-fieldset').classList.toggle('hidden', isEmpty);
        if (isEmpty == false) {
            AUIGrid.resize(`#${gridID}`);
        }
    },

    openPopup(options) {
        const windowID = options.windowID || syn.$w.pageScript.replace('$', '');
        const popupOptions = $object.clone(syn.$w.popupOptions);
        popupOptions.title = options.title;
        popupOptions.src = options.src;
        popupOptions.channelID = windowID;
        popupOptions.isModal = true;
        popupOptions.width = options.width || 720;
        popupOptions.height = options.height || 560;
        popupOptions.notifyActions.push({
            actionID: 'response',
            handler(evt, value) {
                syn.$w.windowClose(windowID);
                options.onResponse(value);
            }
        });
        syn.$w.windowOpen(windowID, popupOptions);
    },

    number(value) {
        return Number(value || 0).toLocaleString('ko-KR');
    },

    storageKey: 'acc-actor',

    start(onReady) {
        $acc.open('acc', async () => {
            await $acc.loadActors();
            await onReady();
        }).catch((error) => $acc.showError(error.message));
    },

    async loadActors() {
        const [users] = await $acc.call({ transactionID: 'ACC000', functionID: 'LD02', outputs: ['Grid'], noProgress: true }) || [[]];
        const list = syn.$l.get('ddlActor');
        const signedInID = window.bearerToken ? syn.$w.User.UserID : '';
        list.replaceChildren(...users.map((user) => new Option(`${user.UserName} (${user.RoleTitle})`, user.UserID)));
        list.value = signedInID || sessionStorage.getItem($acc.storageKey) || users[0].UserID;
        list.disabled = signedInID != '';
        list.addEventListener('change', () => sessionStorage.setItem($acc.storageKey, list.value));

        const button = syn.$l.get('btnSignIn');
        button.classList.toggle('hidden', signedInID != '');
        button.addEventListener('click', () => $acc.signIn(users.find((user) => user.UserID == list.value)));
    },

    async signIn(user) {
        const response = await fetch('/wwwroot/api/dev-account/sign-in', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ UserNo: user.UserID, UserID: user.UserID, UserName: user.UserName, Roles: [user.RoleName] })
        });
        if (response.status == 404) {
            syn.$w.alert('서버의 개발용 로그인이 꺼져 있습니다. 로그인하지 않아도 선택한 처리자로 실습할 수 있습니다');
            return;
        }

        location.reload();
    },

    run(request) {
        return $acc.call({ outputs: ['Form'], ...request, values: { ActorID: syn.$l.get('ddlActor').value, '#UserID': '', ...request.values } });
    },

    newKey() {
        return syn.$l.guid();
    }
};
