### Especificación Técnica y Funcional del Registro gpr15 (R15) en Arquitectura x64

El diseño de un lenguaje de programación o ensamblador moderno requiere establecer una separación tajante entre la sintaxis expuesta al usuario (Frontend) y los mecanismos físicos y de codificación dictados por la arquitectura del procesador (Backend). Dentro de la arquitectura x64 (AMD64 / Intel 64), el registro de propósito general identificado en la sintaxis propuesta como  **gpr15**  cumple el rol del registro extendido final introducido con la expansión a 64 bits en Modo Largo ( *Long Mode* ), tradicionalmente denominado R15.  
Este documento ofrece la especificación técnica completa de gpr15, detallando cómo se estructuran sus accesos en el código fuente y de qué manera el compilador debe traducir y gestionar su codificación y comportamiento en la arquitectura de silicio.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

La sintaxis del lenguaje abstrae la nomenclatura heterogénea heredada de x86 mediante un esquema numérico directo y homogéneo (gpr0 a gpr15), complementado con una notación de rango explícita para definir el ancho de los operandos.

##### 1.1 Identificador Principal y Subregistros Válidos

En la sintaxis propuesta, el registro  **gpr15**  ofrece cuatro formas sintácticas válidas de acceso según la precisión deseada:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr15  (o gpr15:64),64 bits,R15,Acceso al registro completo de 64 bits (bits 63..0).  
gpr15:32,32 bits,R15D,Porción de 32 bits inferiores (bits 31..0).  
gpr15:16,16 bits,R15W,Porción de 16 bits inferiores (bits 15..0).  
gpr15:8,8 bits,R15B,Byte inferior (bits 7..0).

##### 1.2 Restricción Sintáctica Estática: Invalidez de gpr15:8..15

En los primeros cuatro registros (gpr0 a gpr3), se permite el acceso al byte alto mediante la notación gprX:8..15 (AH, CH, DH, BH). Sin embargo, en el registro  **gpr15** , la expresión  **gpr15:8..15**  **es sintácticamente inválida** :

* **Regla de Validación del Frontend** : El analizador sintáctico ( *parser* ) debe emitir un error de compilación inmediato al detectar gpr15:8..15.  
* **Motivación Arquitectural** : La arquitectura x64 no dispone de un subregistro físico para los bits 15..8 en los registros extendidos R8–R15.

##### 1.3 Principios de Homogeneidad en el Frontend

1. **Ortogonalidad Sintáctica** : El acceso a gpr15 comparte exactamente la misma gramática que los demás registros del conjunto, eliminando la necesidad de recordar sufijos alfabéticos como D, W o B.  
2. **Claridad de Operando** : La especificación explícita de tamaño (gpr15:32) facilita la verificación de tipos y previene ambigüedades en instrucciones con operandos inmediatos.

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

La capa del ensamblador y del generador de código debe traducir las instrucciones emitidas con gpr15 a la estructura binaria binivel requerida por el hardware de x64.

##### 2.1 Codificación Binaria y Uso Obligatorio del Prefijo REX

En el código máquina de x64, la selección de gpr15 requiere combinar un índice base de 3 bits con un bit de extensión en el prefijo REX:

* **Índice Binario** : gpr15 se codifica como el índice de 4 bits  **1111b**  (15 en decimal).  
* **Campos ModR/M y SIB** : Los 3 bits inferiores (111b) se ubican en los campos reg, r/m o base/index de los bytes ModR/M y SIB.  
* **Prefijo REX** : La selección del cuarto bit (bit con valor 8\) exige la presencia obligatoria de un byte de prefijo REX (rango 40h–4Fh), donde los bits de extensión REX.R, REX.B o REX.X se establecen en 1 (1000b \+ 0111b \= 1111b).  
* **Direccionamiento de**  **gpr15:8** : La codificación de gpr15:8 requiere imperativamente el prefijo REX para diferenciar R15B de los modos legacy.

##### 2.2 Reglas de Modificación de Bits en Silicio

Al ejecutar instrucciones de escritura sobre gpr15, el archivo de registros físicos aplica comportamientos diferenciados según la porción modificada:

1. **Escritura en**  **gpr15:32**  **(Extensión a Cero)** : Cualquier operación cuyo destino sea gpr15:32 provoca que la ALU limpie automáticamente a cero los 32 bits superiores (bits 63..32). Este diseño elimina las dependencias de datos parciales ( *false dependencies* ), optimizando la ejecución fuera de orden ( *out-of-order execution* ).  
2. **Escritura en**  **gpr15:16**  **y**  **gpr15:8**  **(Preservación de Bits)** : Al escribir en gpr15:16 o gpr15:8, los bits superiores no modificados (bits 63..16 o 63..8) se mantienen intactos.

##### 2.3 Ortogonalidad Pura y Ausencia de Usos Implícitos

A diferencia de los registros primarios (gpr0 a gpr7), el registro  **gpr15**  **no posee usos implícitos en el conjunto de instrucciones base de x64** :

* **Propósito General Puro** : gpr15 opera de manera completamente neutra dentro de la ALU. Ninguna instrucción de cadena, multiplicación, división o control de bucle exige el uso forzado de gpr15.  
* **Uso General por el Compilador** : Esta neutralidad convierte a gpr15 en un registro ideal para la asignación de variables locales de larga duración por parte del asignador de registros ( *register allocator* ).

##### 2.4 Rol en la Convención de Llamadas (ABI)

El comportamiento de gpr15 a través de los límites de las funciones está estrictamente estandarizado por las interfaces de binarios de aplicación:  
Convención ABI,Clasificación,Requisito de Preservación  
"System V AMD64 ABI  (Linux, macOS, BSD)",Callee-Saved  (No Volátil),"La función llamada debe preservar el valor de gpr15. Si lo modifica, debe restaurarlo antes de retornar (RET)."  
Windows x64 ABI,Callee-Saved  (No Volátil),La función llamada debe salvar el valor de gpr15 en el prólogo y restaurarlo en el epílogo.  
La condición de registro  **no volátil**  ( *Callee-Saved* ) en ambas ABIs principales refuerza la utilidad de gpr15 como un contenedor estable para punteros base, estructuras de datos y variables de bucles principales que deban sobrevivir a llamadas de subrutinas.  
